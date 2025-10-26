using UrlShortener.Messaging.Contracts.Attributes;

namespace UrlShortener.Messaging.Contracts.Events;

/// <summary>
/// Event triggered when a shortened URL expires
/// Routes to a separate lifecycle exchange for cleanup operations
/// </summary>
[EventRouting(
    routingKey: "lifecycle.expired",
    Exchange = "urlshortener.lifecycle",
    Description = "Published when a shortened URL expires and should be archived")]
public record UrlExpiredEvent
{
    public required string Hash { get; init; }
    public required DateTimeOffset ExpiredAt { get; init; }
    public int TotalClicks { get; init; }
}
