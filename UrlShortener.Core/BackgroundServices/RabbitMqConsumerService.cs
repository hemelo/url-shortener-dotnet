using System.Text;
using System.Text.Json;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using UrlShortener.Core.Domain.Events;
using UrlShortener.Core.Infrastructure.Messaging;

namespace UrlShortener.Core.BackgroundServices;

/// <summary>
/// Background service that consumes events from RabbitMQ
/// Horizontally scalable - run multiple instances for high throughput
/// </summary>
public class RabbitMqConsumerService : BackgroundService
{
    private readonly IServiceProvider _serviceProvider;
    private readonly ILogger<RabbitMqConsumerService> _logger;
    private readonly IConnection _connection;
    private IModel? _channel;
    private readonly string _queueName;
    private readonly string _exchangeName;
    private readonly int _prefetchCount;

    public RabbitMqConsumerService(
        IServiceProvider serviceProvider,
        IConnection connection,
        IConfiguration configuration,
        ILogger<RabbitMqConsumerService> logger)
    {
        _serviceProvider = serviceProvider;
        _connection = connection;
        _logger = logger;
        _queueName = configuration["RabbitMQ:QueueName"] ?? "urlshortener.clicks";
        _exchangeName = configuration["RabbitMQ:ExchangeName"] ?? "urlshortener.events";
        _prefetchCount = configuration.GetValue<int>("RabbitMQ:PrefetchCount", 100);
    }

    protected override Task ExecuteAsync(CancellationToken stoppingToken)
    {
        stoppingToken.Register(() => _logger.LogInformation("RabbitMQ consumer is stopping"));

        _channel = _connection.CreateModel();

        // Configure QoS - process messages in batches for better throughput
        _channel.BasicQos(prefetchSize: 0, prefetchCount: (ushort)_prefetchCount, global: false);

        // Declare queue with durability and dead-letter exchange for failed messages
        var deadLetterExchange = $"{_exchangeName}.dlx";
        var deadLetterQueue = $"{_queueName}.dlq";

        _channel.ExchangeDeclare(deadLetterExchange, ExchangeType.Direct, durable: true);
        _channel.QueueDeclare(deadLetterQueue, durable: true, exclusive: false, autoDelete: false);
        _channel.QueueBind(deadLetterQueue, deadLetterExchange, "");

        var queueArgs = new Dictionary<string, object>
        {
            { "x-dead-letter-exchange", deadLetterExchange },
            { "x-queue-type", "quorum" } // Use quorum queues for better reliability
        };

        _channel.QueueDeclare(
            queue: _queueName,
            durable: true,
            exclusive: false,
            autoDelete: false,
            arguments: queueArgs);

        // Bind to click events
        _channel.QueueBind(_queueName, _exchangeName, "url.urlclickedevent");

        var consumer = new AsyncEventingBasicConsumer(_channel);
        consumer.Received += async (model, ea) =>
        {
            try
            {
                await ProcessMessageAsync(ea, stoppingToken);
                _channel.BasicAck(ea.DeliveryTag, multiple: false);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error processing message, sending to DLQ");

                // Reject and send to dead-letter queue
                _channel.BasicNack(ea.DeliveryTag, multiple: false, requeue: false);
            }
        };

        _channel.BasicConsume(queue: _queueName, autoAck: false, consumer: consumer);

        _logger.LogInformation(
            "RabbitMQ consumer started. Queue: {Queue}, PrefetchCount: {PrefetchCount}",
            _queueName, _prefetchCount);

        return Task.CompletedTask;
    }

    private async Task ProcessMessageAsync(BasicDeliverEventArgs ea, CancellationToken cancellationToken)
    {
        var body = ea.Body.ToArray();
        var message = Encoding.UTF8.GetString(body);

        _logger.LogDebug("Received message: {Message}", message);

        // Deserialize based on event type
        var eventType = ea.BasicProperties.Type;

        if (eventType == nameof(UrlClickedEvent))
        {
            var clickEvent = JsonSerializer.Deserialize<UrlClickedEvent>(message, new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase
            });

            if (clickEvent is null)
            {
                _logger.LogWarning("Failed to deserialize UrlClickedEvent");
                return;
            }

            // Use scoped service to handle the event
            using var scope = _serviceProvider.CreateScope();
            var eventConsumer = scope.ServiceProvider.GetRequiredService<IEventConsumer<UrlClickedEvent>>();
            await eventConsumer.HandleAsync(clickEvent, cancellationToken);
        }
    }

    public override void Dispose()
    {
        _channel?.Close();
        _channel?.Dispose();
        base.Dispose();
    }
}
