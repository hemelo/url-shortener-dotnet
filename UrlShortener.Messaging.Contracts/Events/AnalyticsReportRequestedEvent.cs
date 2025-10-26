using UrlShortener.Messaging.Contracts.Attributes;

namespace UrlShortener.Messaging.Contracts.Events;

/// <summary>
/// Event triggered when a user requests an analytics report
/// Routes to analytics exchange for report generation
/// </summary>
[EventRouting(
    RoutingKey = "analytics.report.requested",
    Exchange = "urlshortener.analytics",
    Description = "Published when a user requests an analytics report")]
public record AnalyticsReportRequestedEvent
{
    public required string UserId { get; init; }
    public required string ReportType { get; init; }
    public required DateTimeOffset StartDate { get; init; }
    public required DateTimeOffset EndDate { get; init; }
    public string? UrlFilter { get; init; }
}
