using UrlShortener.Messaging.Contracts.Attributes;

namespace UrlShortener.Messaging.Contracts.Events;

/// <summary>
/// Event triggered when a new shortened URL is created
/// Routes to the main exchange for URL management operations
/// </summary>
[EventRouting(
    routingKey: "url.{eventType}",
    Exchange = "urlshortener.events",
    Description = "Published when a new shortened URL is created")]
public record UrlCreatedEvent
{
    public required string Hash { get; init; }
    public required string OriginalUrl { get; init; }
    public required string CreatedBy { get; init; }
    public required DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset? ExpiresAt { get; init; }
}
