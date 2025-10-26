using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Polly;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using UrlShortener.Consumers.Configuration;
using UrlShortener.Consumers.Infrastructure.Resilience;
using UrlShortener.Messaging.Contracts.Interfaces;

namespace UrlShortener.Consumers.Services;

/// <summary>
/// Generic RabbitMQ consumer service that can handle multiple queue configurations
/// Each instance manages one queue with its own consumer
/// </summary>
public class RabbitMqConsumerService : BackgroundService
{
    private readonly IServiceProvider _serviceProvider;
    private readonly ILogger<RabbitMqConsumerService> _logger;
    private readonly IConnection _connection;
    private readonly ConsumerQueueOptions _queueConfig;
    private readonly string _exchangeName;
    private IChannel? _channel;
    private readonly ResiliencePipeline _retryPolicy;

    public RabbitMqConsumerService(
        IServiceProvider serviceProvider,
        IConnection connection,
        IOptions<RabbitMqOptions> options,
        ConsumerQueueOptions queueConfig,
        ILogger<RabbitMqConsumerService> logger)
    {
        _serviceProvider = serviceProvider;
        _connection = connection;
        _queueConfig = queueConfig;
        _exchangeName = options.Value.ExchangeName;
        _logger = logger;

        // Create exponential backoff retry policy
        _retryPolicy = ResiliencePolicies.CreateDatabaseRetryPolicy(logger);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        stoppingToken.Register(() => _logger.LogInformation(
            "RabbitMQ consumer for queue {QueueName} is stopping", _queueConfig.QueueName));

        _channel = await _connection.CreateChannelAsync(cancellationToken: stoppingToken);

        // Configure QoS - process messages in batches for better throughput
        await _channel.BasicQosAsync(prefetchSize: 0, prefetchCount: (ushort)_queueConfig.PrefetchCount, global: false, cancellationToken: stoppingToken);

        // Declare queue with durability and dead-letter exchange for failed messages
        var deadLetterExchange = $"{_exchangeName}.dlx";
        var deadLetterQueue = $"{_queueConfig.QueueName}.dlq";

        await _channel.ExchangeDeclareAsync(deadLetterExchange, ExchangeType.Direct, durable: true, autoDelete: false, arguments: null, cancellationToken: stoppingToken);
        await _channel.QueueDeclareAsync(deadLetterQueue, durable: true, exclusive: false, autoDelete: false, arguments: null, cancellationToken: stoppingToken);
        await _channel.QueueBindAsync(deadLetterQueue, deadLetterExchange, "", arguments: null, cancellationToken: stoppingToken);

        var queueArgs = new Dictionary<string, object?>
        {
            { "x-dead-letter-exchange", deadLetterExchange },
            { "x-queue-type", "quorum" } // Use quorum queues for better reliability
        };

        await _channel.QueueDeclareAsync(
            queue: _queueConfig.QueueName,
            durable: true,
            exclusive: false,
            autoDelete: false,
            arguments: queueArgs,
            cancellationToken: stoppingToken);

        // Bind to the configured routing key
        await _channel.QueueBindAsync(_queueConfig.QueueName, _exchangeName, _queueConfig.RoutingKey, arguments: null, cancellationToken: stoppingToken);

        var consumer = new AsyncEventingBasicConsumer(_channel);
        consumer.ReceivedAsync += async (model, ea) =>
        {
            var retryCount = GetRetryCount(ea);

            try
            {
                // Execute with retry policy for transient errors
                await _retryPolicy.ExecuteAsync(async ct =>
                {
                    await ProcessMessageAsync(ea, ct);
                }, stoppingToken);

                await _channel.BasicAckAsync(ea.DeliveryTag, multiple: false, cancellationToken: stoppingToken);
            }
            catch (Exception ex)
            {
                await HandleMessageFailureAsync(ea, ex, retryCount, stoppingToken);
            }
        };

        await _channel.BasicConsumeAsync(queue: _queueConfig.QueueName, autoAck: false, consumer: consumer, cancellationToken: stoppingToken);

        _logger.LogInformation(
            "RabbitMQ consumer started. Queue: {Queue}, RoutingKey: {RoutingKey}, EventType: {EventType}, PrefetchCount: {PrefetchCount}",
            _queueConfig.QueueName, _queueConfig.RoutingKey, _queueConfig.EventType, _queueConfig.PrefetchCount);

        // Keep the service running until cancellation is requested
        try
        {
            await Task.Delay(Timeout.Infinite, stoppingToken);
        }
        catch (TaskCanceledException)
        {
            // Expected when the service is stopping
            _logger.LogInformation("RabbitMQ consumer for queue {QueueName} received stop signal", _queueConfig.QueueName);
        }
    }

    private async Task ProcessMessageAsync(BasicDeliverEventArgs ea, CancellationToken cancellationToken)
    {
        var body = ea.Body.ToArray();
        var message = Encoding.UTF8.GetString(body);

        _logger.LogDebug("Received message on queue {Queue}: {Message}", _queueConfig.QueueName, message);

        var eventType = ea.BasicProperties.Type;

        if (eventType != _queueConfig.EventType)
        {
            _logger.LogError(
                "Event type mismatch. Expected: {Expected}, Received: {Received}. Message will be rejected and sent to DLQ",
                _queueConfig.EventType, eventType);

            // Throw exception to trigger DLQ routing instead of silently dropping the message
            throw new InvalidOperationException(
                $"Event type mismatch. Expected: {_queueConfig.EventType}, Received: {eventType}");
        }

        // Use scoped service to handle the event based on event type
        using var scope = _serviceProvider.CreateScope();

        // Dynamically resolve the consumer based on event type
        await RouteEventToConsumerAsync(scope.ServiceProvider, message, eventType, cancellationToken);
    }

    private async Task RouteEventToConsumerAsync(
        IServiceProvider serviceProvider,
        string message,
        string eventType,
        CancellationToken cancellationToken)
    {
        // Route to the appropriate consumer based on event type
        switch (eventType)
        {
            case "UrlClickedEvent":
                await HandleUrlClickedEventAsync(serviceProvider, message, cancellationToken);
                break;

            default:
                _logger.LogWarning("No consumer registered for event type: {EventType}", eventType);
                break;
        }
    }

    private async Task HandleUrlClickedEventAsync(
        IServiceProvider serviceProvider,
        string message,
        CancellationToken cancellationToken)
    {
        var clickEvent = JsonSerializer.Deserialize<Messaging.Contracts.Events.UrlClickedEvent>(message, new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase
        });

        if (clickEvent is null)
        {
            _logger.LogWarning("Failed to deserialize UrlClickedEvent");
            return;
        }

        var eventConsumer = serviceProvider.GetRequiredService<IEventConsumer<Messaging.Contracts.Events.UrlClickedEvent>>();
        await eventConsumer.HandleAsync(clickEvent, cancellationToken);
    }

    private async Task HandleMessageFailureAsync(
        BasicDeliverEventArgs ea,
        Exception exception,
        int retryCount,
        CancellationToken cancellationToken)
    {
        if (retryCount < _queueConfig.MaxRetryAttempts)
        {
            // Increment retry count and requeue with delay
            var delay = TimeSpan.FromMilliseconds(Math.Pow(2, retryCount) * 1000); // Exponential backoff

            _logger.LogWarning(
                exception,
                "Message processing failed on queue {Queue} (attempt {Retry}/{Max}). Retrying after {Delay}ms",
                _queueConfig.QueueName,
                retryCount + 1,
                _queueConfig.MaxRetryAttempts,
                delay.TotalMilliseconds);

            // Wait before requeuing - pass cancellation token for responsive shutdown
            try
            {
                await Task.Delay(delay, cancellationToken);
            }
            catch (TaskCanceledException)
            {
                // If shutdown is requested during delay, still nack the message so it can be reprocessed
                _logger.LogInformation(
                    "Shutdown requested during retry delay. Message will be negatively acknowledged for reprocessing");
                await _channel!.BasicNackAsync(ea.DeliveryTag, multiple: false, requeue: true, cancellationToken: CancellationToken.None);
                return;
            }

            // Requeue the message with updated retry count
            var newHeaders = new Dictionary<string, object?>(ea.BasicProperties.Headers ?? new Dictionary<string, object?>())
            {
                ["x-retry-count"] = retryCount + 1
            };

            var properties = new BasicProperties
            {
                Headers = newHeaders,
                Persistent = true,
                ContentType = ea.BasicProperties.ContentType,
                Type = ea.BasicProperties.Type
            };

            await _channel!.BasicPublishAsync(
                exchange: _exchangeName,
                routingKey: ea.RoutingKey,
                mandatory: false,
                basicProperties: properties,
                body: ea.Body,
                cancellationToken: cancellationToken);

            // Acknowledge original message
            await _channel.BasicAckAsync(ea.DeliveryTag, multiple: false, cancellationToken: cancellationToken);
        }
        else
        {
            // Max retries exceeded, send to DLQ
            _logger.LogError(
                exception,
                "Message processing failed on queue {Queue} after {MaxRetries} attempts. Sending to DLQ",
                _queueConfig.QueueName,
                _queueConfig.MaxRetryAttempts);

            await _channel!.BasicNackAsync(ea.DeliveryTag, multiple: false, requeue: false, cancellationToken: cancellationToken);
        }
    }

    private static int GetRetryCount(BasicDeliverEventArgs ea)
    {
        if (ea.BasicProperties.Headers != null &&
            ea.BasicProperties.Headers.TryGetValue("x-retry-count", out var retryCountObj))
        {
            return retryCountObj switch
            {
                int count => count,
                long longCount => (int)longCount,
                byte byteCount => byteCount,
                sbyte sbyteCount => sbyteCount,
                short shortCount => shortCount,
                ushort ushortCount => ushortCount,
                uint uintCount => (int)uintCount,
                byte[] bytes when bytes.Length == 4 => BitConverter.ToInt32(bytes, 0),
                byte[] bytes when bytes.Length == 8 => (int)BitConverter.ToInt64(bytes, 0),
                _ => 0
            };
        }
        return 0;
    }

    public override void Dispose()
    {
        _channel?.Dispose();
        base.Dispose();
    }
}
