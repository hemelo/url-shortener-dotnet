namespace UrlShortener.Messaging.Contracts.Interfaces;

/// <summary>
/// Interface for handling consumed events from a message broker
/// </summary>
public interface IEventConsumer<TEvent> where TEvent : class
{
    /// <summary>
    /// Handles a consumed event
    /// </summary>
    Task HandleAsync(TEvent @event, CancellationToken cancellationToken = default);
}
