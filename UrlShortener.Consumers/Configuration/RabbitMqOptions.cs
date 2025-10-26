namespace UrlShortener.Consumers.Configuration;

/// <summary>
/// RabbitMQ connection configuration
/// </summary>
public class RabbitMqOptions
{
    public const string SectionName = "RabbitMQ";

    public string Host { get; set; } = "localhost";
    public int Port { get; set; } = 5672;
    public string Username { get; set; } = "guest";
    public string Password { get; set; } = "guest";
    public string ExchangeName { get; set; } = "urlshortener.events";

    /// <summary>
    /// Configuration for multiple consumer queues
    /// </summary>
    public List<ConsumerQueueOptions> Queues { get; set; } = new();
}

/// <summary>
/// Configuration for individual consumer queue
/// </summary>
public class ConsumerQueueOptions
{
    public required string QueueName { get; set; }
    public required string RoutingKey { get; set; }
    public required string EventType { get; set; }
    public int PrefetchCount { get; set; } = 100;
    public int MaxRetryAttempts { get; set; } = 3;
    public bool Enabled { get; set; } = true;
}
