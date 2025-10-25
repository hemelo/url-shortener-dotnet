namespace UrlShortener.Core.Domain.Events;

public record UrlClickedEvent
{
    public required string Hash { get; init; }
    public required string IpAddress { get; init; }
    public required string UserAgent { get; init; }
    public required DateTimeOffset ClickedAt { get; init; }
    public string? Referrer { get; init; }
    public string? Country { get; init; }
    public string? City { get; init; }
}
