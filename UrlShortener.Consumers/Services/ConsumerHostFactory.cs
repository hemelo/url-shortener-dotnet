using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using UrlShortener.Consumers.Configuration;

namespace UrlShortener.Consumers.Services;

/// <summary>
/// Factory for creating RabbitMQ consumer service instances
/// Centralizes consumer creation logic and manages dependencies
/// Used by Program.cs to create consumer instances for each configured queue
/// </summary>
public class ConsumerHostFactory
{
    private readonly IServiceProvider _serviceProvider;
    private readonly IConnection _connection;
    private readonly IOptions<RabbitMqOptions> _options;
    private readonly ILoggerFactory _loggerFactory;

    public ConsumerHostFactory(
        IServiceProvider serviceProvider,
        IConnection connection,
        IOptions<RabbitMqOptions> options,
        ILoggerFactory loggerFactory)
    {
        _serviceProvider = serviceProvider;
        _connection = connection;
        _options = options;
        _loggerFactory = loggerFactory;
    }

    /// <summary>
    /// Creates a consumer instance for a specific queue configuration
    /// </summary>
    public RabbitMqConsumerService CreateConsumer(ConsumerQueueOptions queueConfig)
    {
        var logger = _loggerFactory.CreateLogger<RabbitMqConsumerService>();

        return new RabbitMqConsumerService(
            _serviceProvider,
            _connection,
            _options,
            queueConfig,
            logger);
    }
}
