namespace UrlShortener.Core.Shared.Extensions;

/// <summary>
/// Extension methods for retrieving correlation IDs from HttpContext.
/// </summary>
public static class CorrelationIdExtensions
{
    private const string CorrelationIdHeader = "X-Correlation-Id";

    /// <summary>
    /// Gets the correlation ID from the current HttpContext.
    /// </summary>
    public static string? GetCorrelationId(this HttpContext context)
    {
        return context.Items.TryGetValue(CorrelationIdHeader, out var correlationId)
            ? correlationId?.ToString()
            : null;
    }

    /// <summary>
    /// Gets the correlation ID from IHttpContextAccessor.
    /// </summary>
    public static string? GetCorrelationId(this IHttpContextAccessor httpContextAccessor)
    {
        return httpContextAccessor.HttpContext?.GetCorrelationId();
    }
}
