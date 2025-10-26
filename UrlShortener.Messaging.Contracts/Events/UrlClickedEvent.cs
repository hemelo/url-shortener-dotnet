using UrlShortener.Messaging.Contracts.Attributes;

namespace UrlShortener.Messaging.Contracts.Events;

/// <summary>
/// Event triggered when a shortened URL is clicked
/// </summary>
[EventRouting(
    RoutingKey = "urlshortener.clicked",
    Exchange = "urlshortener.events",
    Description = "Published when a user clicks on a shortened URL")]
public record UrlClickedEvent
{
    public required string Hash { get; init; }
    public required string IpAddress { get; init; }
    public required string UserAgent { get; init; }
    public required DateTimeOffset ClickedAt { get; init; }
    public string? Referrer { get; init; }
    public string? Country { get; init; }
    public string? City { get; init; }

    /// <summary>
    /// Correlation ID for distributed tracing across API and consumers
    /// </summary>
    public string? CorrelationId { get; init; }
}
