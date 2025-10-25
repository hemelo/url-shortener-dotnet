namespace UrlShortener.Core.Infrastructure.Messaging;

public interface IEventConsumer<TEvent> where TEvent : class
{
    Task HandleAsync(TEvent @event, CancellationToken cancellationToken = default);
}
