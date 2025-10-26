using Serilog.Context;

namespace UrlShortener.Core.Shared.Middleware;

/// <summary>
/// Middleware that ensures every request has a correlation ID for distributed tracing.
/// This ID is propagated through logs, responses, and downstream services.
/// </summary>
public class CorrelationIdMiddleware
{
    private const string CorrelationIdHeader = "X-Correlation-Id";
    private readonly RequestDelegate _next;
    private readonly ILogger<CorrelationIdMiddleware> _logger;

    public CorrelationIdMiddleware(RequestDelegate next, ILogger<CorrelationIdMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        var correlationId = GetOrCreateCorrelationId(context);

        // Add correlation ID to HttpContext for easy access
        context.Items[CorrelationIdHeader] = correlationId;

        // Add to response headers for client visibility
        context.Response.Headers.TryAdd(CorrelationIdHeader, correlationId);

        // Push correlation ID to Serilog LogContext
        using (LogContext.PushProperty("CorrelationId", correlationId))
        using (LogContext.PushProperty("RequestPath", context.Request.Path))
        using (LogContext.PushProperty("RequestMethod", context.Request.Method))
        {
            _logger.LogDebug("Request started with correlation ID {CorrelationId}", correlationId);

            await _next(context);

            _logger.LogDebug("Request completed with correlation ID {CorrelationId}, status code {StatusCode}",
                correlationId, context.Response.StatusCode);
        }
    }

    private string GetOrCreateCorrelationId(HttpContext context)
    {
        // Try to get correlation ID from request headers (for downstream calls)
        if (context.Request.Headers.TryGetValue(CorrelationIdHeader, out var correlationId)
            && !string.IsNullOrWhiteSpace(correlationId))
        {
            _logger.LogDebug("Using existing correlation ID from request header: {CorrelationId}", correlationId.ToString());
            return correlationId!;
        }

        // Generate new correlation ID
        var newCorrelationId = Guid.NewGuid().ToString();
        _logger.LogDebug("Generated new correlation ID: {CorrelationId}", newCorrelationId);
        return newCorrelationId;
    }
}

/// <summary>
/// Extension methods for registering correlation ID middleware.
/// </summary>
public static class CorrelationIdMiddlewareExtensions
{
    public static IApplicationBuilder UseCorrelationId(this IApplicationBuilder app)
    {
        return app.UseMiddleware<CorrelationIdMiddleware>();
    }
}
