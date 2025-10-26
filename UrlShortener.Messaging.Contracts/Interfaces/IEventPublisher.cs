namespace UrlShortener.Messaging.Contracts.Interfaces;

/// <summary>
/// Interface for publishing events to a message broker
/// </summary>
public interface IEventPublisher
{
    /// <summary>
    /// Publishes an event asynchronously
    /// </summary>
    Task PublishAsync<TEvent>(TEvent @event, CancellationToken cancellationToken = default)
        where TEvent : class;

    /// <summary>
    /// Publishes an event synchronously (fire-and-forget)
    /// </summary>
    void Publish<TEvent>(TEvent @event) where TEvent : class;
}
