using System.Collections.Concurrent;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Polly;
using RabbitMQ.Client;
using UrlShortener.Core.Infrastructure.Resilience;
using UrlShortener.Messaging.Contracts.Attributes;

namespace UrlShortener.Core.Infrastructure.Messaging;

/// <summary>
/// Production-ready RabbitMQ event publisher with built-in resilience:
/// - Thread-safe channel pooling for concurrent publishing
/// - Dynamic routing per event type via EventRoutingAttribute
/// - Automatic retry with exponential backoff + jitter
/// - Circuit breaker to prevent cascade failures
/// - Publisher confirms for guaranteed delivery
/// - Timeout protection
/// </summary>
public sealed class RabbitMqEventPublisher : IEventPublisher, IDisposable
{
    private readonly IConnection _connection;
    private readonly ILogger<RabbitMqEventPublisher> _logger;
    private readonly string _defaultExchangeName;
    private readonly IAsyncPolicy _resiliencePolicy;

    // Channel pool for thread-safe concurrent publishing
    // RabbitMQ channels are NOT thread-safe - we need one per concurrent operation
    private readonly ConcurrentBag<IModel> _channelPool = new();
    private readonly SemaphoreSlim _channelPoolLock = new(1, 1);
    private readonly int _maxPoolSize;

    // Track which exchanges have been declared to avoid redundant declarations
    private readonly ConcurrentDictionary<string, bool> _declaredExchanges = new();
    private bool _disposed;

    public RabbitMqEventPublisher(
        IConnection connection,
        ILogger<RabbitMqEventPublisher> logger,
        IConfiguration configuration)
    {
        _connection = connection ?? throw new ArgumentNullException(nameof(connection));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _defaultExchangeName = configuration["RabbitMQ:ExchangeName"] ?? "urlshortener.events";
        _maxPoolSize = configuration.GetValue<int>("RabbitMQ:ChannelPoolSize", 10);

        // Create resilience policy: Retry -> Circuit Breaker -> Timeout
        _resiliencePolicy = ResiliencePolicies.CreateMessagingResiliencePolicy(logger);
    }

    public async Task PublishAsync<TEvent>(TEvent @event, CancellationToken cancellationToken = default)
        where TEvent : class
    {
        if (@event == null) throw new ArgumentNullException(nameof(@event));
        if (_disposed) throw new ObjectDisposedException(nameof(RabbitMqEventPublisher));

        var eventType = typeof(TEvent);
        var routingMetadata = GetEventRoutingMetadata(eventType);

        await _resiliencePolicy.ExecuteAsync(async () =>
        {
            await PublishWithConfirmAsync(@event, eventType.Name, routingMetadata, cancellationToken);
        });
    }

    public void Publish<TEvent>(TEvent @event) where TEvent : class
    {
        if (@event == null) throw new ArgumentNullException(nameof(@event));
        if (_disposed) throw new ObjectDisposedException(nameof(RabbitMqEventPublisher));

        try
        {
            var eventType = typeof(TEvent);
            var routingMetadata = GetEventRoutingMetadata(eventType);

            _resiliencePolicy.ExecuteAsync(async () =>
            {
                await PublishWithConfirmAsync(@event, eventType.Name, routingMetadata, CancellationToken.None);
            }).GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to publish event {EventType}. Event will be lost.", typeof(TEvent).Name);
            // Swallow exception for fire-and-forget semantics
            // In a real system, consider dead-letter queue or persistent retry store
        }
    }

    private async Task PublishWithConfirmAsync<TEvent>(
        TEvent @event,
        string eventTypeName,
        EventRoutingMetadata routingMetadata,
        CancellationToken cancellationToken)
        where TEvent : class
    {
        var channel = await AcquireChannelAsync(routingMetadata.Exchange, cancellationToken);

        try
        {
            var message = JsonSerializer.Serialize(@event, new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase
            });

            var body = Encoding.UTF8.GetBytes(message);
            var properties = CreateMessageProperties(channel, eventTypeName);

            // Publish with mandatory flag - will return message if no queue bound
            channel.BasicPublish(
                exchange: routingMetadata.Exchange,
                routingKey: routingMetadata.RoutingKey,
                mandatory: false, // Set to true if you want unroutable message returns
                basicProperties: properties,
                body: body);

            // Wait for publisher confirm (if enabled on channel)
            // This ensures the message reached RabbitMQ server successfully
            if (channel.IsOpen)
            {
                channel.WaitForConfirmsOrDie(TimeSpan.FromSeconds(5));

                _logger.LogDebug(
                    "Published event {EventType} to exchange '{Exchange}' with routing key '{RoutingKey}'",
                    eventTypeName, routingMetadata.Exchange, routingMetadata.RoutingKey);
            }
            else
            {
                throw new InvalidOperationException("Channel closed unexpectedly during publish");
            }
        }
        finally
        {
            ReleaseChannel(channel);
        }
    }

    private async Task<IModel> AcquireChannelAsync(string exchangeName, CancellationToken cancellationToken)
    {
        // Try to get an existing channel from the pool
        if (_channelPool.TryTake(out var channel) && channel.IsOpen)
        {
            // Ensure the exchange is declared for this event
            await EnsureExchangeDeclaredAsync(channel, exchangeName, cancellationToken);
            return channel;
        }

        // Need to create a new channel
        await _channelPoolLock.WaitAsync(cancellationToken);
        try
        {
            // Double-check pool after acquiring lock
            if (_channelPool.TryTake(out channel) && channel.IsOpen)
            {
                await EnsureExchangeDeclaredAsync(channel, exchangeName, cancellationToken);
                return channel;
            }

            // Create new channel with publisher confirms enabled
            channel = _connection.CreateModel();
            channel.ConfirmSelect(); // Enable publisher confirms for guaranteed delivery

            // Declare exchange for this event
            await EnsureExchangeDeclaredAsync(channel, exchangeName, cancellationToken);

            return channel;
        }
        finally
        {
            _channelPoolLock.Release();
        }
    }

    private async Task EnsureExchangeDeclaredAsync(IModel channel, string exchangeName, CancellationToken cancellationToken)
    {
        // Check if we've already declared this exchange
        if (_declaredExchanges.ContainsKey(exchangeName))
        {
            return;
        }

        await Task.Run(() =>
        {
            // Declare exchange (idempotent operation)
            channel.ExchangeDeclare(
                exchange: exchangeName,
                type: ExchangeType.Topic,
                durable: true,
                autoDelete: false);

            _declaredExchanges.TryAdd(exchangeName, true);
            _logger.LogInformation("Declared topic exchange: {ExchangeName}", exchangeName);
        }, cancellationToken);
    }

    private void ReleaseChannel(IModel channel)
    {
        if (channel == null) return;

        // Only return healthy channels to the pool
        if (channel.IsOpen && _channelPool.Count < _maxPoolSize)
        {
            _channelPool.Add(channel);
        }
        else
        {
            // Dispose unhealthy or excess channels
            try
            {
                channel.Close();
                channel.Dispose();
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Error disposing channel");
            }
        }
    }

    private IBasicProperties CreateMessageProperties(IModel channel, string eventType)
    {
        var properties = channel.CreateBasicProperties();
        properties.Persistent = true; // Survive broker restarts
        properties.ContentType = "application/json";
        properties.ContentEncoding = "utf-8";
        properties.Type = eventType;
        properties.Timestamp = new AmqpTimestamp(DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        properties.DeliveryMode = 2; // Persistent

        // Add correlation ID for tracing
        properties.CorrelationId = Guid.NewGuid().ToString();
        properties.AppId = "url-shortener-core";

        return properties;
    }

    /// <summary>
    /// Extracts routing metadata from EventRoutingAttribute or uses defaults
    /// </summary>
    private EventRoutingMetadata GetEventRoutingMetadata(Type eventType)
    {
        var attribute = eventType.GetCustomAttribute<EventRoutingAttribute>();

        if (attribute != null)
        {
            var exchange = attribute.Exchange ?? _defaultExchangeName;
            var routingKey = ReplaceRoutingKeyPlaceholders(attribute.RoutingKey, eventType.Name);

            return new EventRoutingMetadata(exchange, routingKey);
        }

        // Fallback to default routing pattern
        var defaultRoutingKey = $"url.{eventType.Name.ToLowerInvariant()}";
        _logger.LogWarning(
            "Event type {EventType} missing [EventRouting] attribute. Using default routing: {Exchange} -> {RoutingKey}",
            eventType.Name, _defaultExchangeName, defaultRoutingKey);

        return new EventRoutingMetadata(_defaultExchangeName, defaultRoutingKey);
    }

    /// <summary>
    /// Replaces placeholders in routing key pattern
    /// </summary>
    private static string ReplaceRoutingKeyPlaceholders(string pattern, string eventTypeName)
    {
        return pattern
            .Replace("{EventType}", eventTypeName, StringComparison.Ordinal)
            .Replace("{eventType}", eventTypeName.ToLowerInvariant(), StringComparison.Ordinal);
    }

    public void Dispose()
    {
        if (_disposed) return;

        _disposed = true;

        // Dispose all pooled channels
        while (_channelPool.TryTake(out var channel))
        {
            try
            {
                if (channel.IsOpen)
                {
                    channel.Close();
                }
                channel.Dispose();
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Error disposing pooled channel during shutdown");
            }
        }

        _channelPoolLock?.Dispose();

        // Note: DO NOT dispose _connection - it's owned by DI container
        // The singleton IConnection will be disposed by the container on shutdown

        _logger.LogInformation("RabbitMqEventPublisher disposed");
    }
}

/// <summary>
/// Internal record to hold event routing metadata
/// </summary>
internal record EventRoutingMetadata(string Exchange, string RoutingKey);
