namespace UrlShortener.Core.Infrastructure.Messaging;

public interface IEventPublisher
{
    Task PublishAsync<TEvent>(TEvent @event, CancellationToken cancellationToken = default)
        where TEvent : class;

    void Publish<TEvent>(TEvent @event) where TEvent : class;
}
