using System.Diagnostics;
using UrlShortener.Core.Infrastructure.Observability;

namespace UrlShortener.Core.Shared.Middleware;

/// <summary>
/// Middleware to automatically track HTTP request metrics including
/// latency, status codes, and request counts.
/// </summary>
public class MetricsMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<MetricsMiddleware> _logger;

    public MetricsMiddleware(RequestDelegate next, ILogger<MetricsMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context, MetricsCollector metrics)
    {
        var stopwatch = Stopwatch.StartNew();
        var path = context.Request.Path.Value ?? "/";

        try
        {
            await _next(context);
        }
        finally
        {
            stopwatch.Stop();
            var durationMs = stopwatch.Elapsed.TotalMilliseconds;

            // Track redirect operations
            if (path.StartsWith("/api/v1/shortUrl/", StringComparison.OrdinalIgnoreCase))
            {
                var hash = path.Split('/').LastOrDefault() ?? "unknown";

                if (context.Response.StatusCode == 302)
                {
                    metrics.RecordUrlRedirect(hash, "redirect_endpoint");
                    metrics.RecordRedirectLatency(durationMs, cacheHit: false);
                }
                else if (context.Response.StatusCode == 404)
                {
                    metrics.RecordUrlNotFound(hash);
                }
            }
            // Track URL creation operations
            else if (path.Equals("/api/v1/data/shorten", StringComparison.OrdinalIgnoreCase)
                     && context.Request.Method == "POST")
            {
                if (context.Response.StatusCode is >= 200 and < 300)
                {
                    metrics.RecordCreateUrlLatency(durationMs, success: true);
                }
                else
                {
                    metrics.RecordCreateUrlLatency(durationMs, success: false);
                }
            }
        }
    }
}

/// <summary>
/// Extension methods for registering metrics middleware.
/// </summary>
public static class MetricsMiddlewareExtensions
{
    public static IApplicationBuilder UseMetrics(this IApplicationBuilder builder)
    {
        return builder.UseMiddleware<MetricsMiddleware>();
    }
}
