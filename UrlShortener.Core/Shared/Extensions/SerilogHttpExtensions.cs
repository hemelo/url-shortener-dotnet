using System.Diagnostics;
using Microsoft.AspNetCore.Http;
using Serilog;
using UrlShortener.Core.Shared.Utilities;
using ILogger = Serilog.ILogger;

namespace UrlShortener.Core.Shared.Extensions;

/// <summary>
/// Extension methods for enriching Serilog logs with HTTP request context and correlation information.
/// </summary>
public static class SerilogHttpExtensions
{
    private const string CorrelationIdHeader = "X-Correlation-Id";

    /// <summary>
    /// Enriches the logger with detailed HTTP request context including correlation ID.
    /// </summary>
    public static ILogger WithRequest(this ILogger log, HttpContext ctx)
    {
        var (ip, src) = ClientIpHelper.GetClientIp(ctx);

        var enrichedLogger = log
            .ForContext("ClientIp", ip)
            .ForContext("ClientIpSource", src)
            .ForContext("UserAgent", ctx.Request.Headers.UserAgent.ToString())
            .ForContext("RequestPath", ctx.Request.Path.ToString())
            .ForContext("RequestMethod", ctx.Request.Method);

        // Use CorrelationIdExtensions instead of local method
        var ctxCorrelationId = CorrelationIdExtensions.GetCorrelationId(ctx);
        if (!string.IsNullOrWhiteSpace(ctxCorrelationId))
        {
            enrichedLogger = enrichedLogger.ForContext("CorrelationId", ctxCorrelationId);
        }

        // Add trace context if available (for Jaeger/OpenTelemetry integration)
        var activity = Activity.Current;
        if (activity != null)
        {
            enrichedLogger = enrichedLogger
                .ForContext("TraceId", activity.TraceId.ToString())
                .ForContext("SpanId", activity.SpanId.ToString());
        }

        return enrichedLogger;
    }


    /// <summary>
    /// Enriches the logger with operation timing information.
    /// </summary>
    public static ILogger WithOperation(this ILogger log, string operationName, long? durationMs = null)
    {
        var enrichedLogger = log.ForContext("OperationName", operationName);

        if (durationMs.HasValue)
        {
            enrichedLogger = enrichedLogger.ForContext("DurationMs", durationMs.Value);
        }

        return enrichedLogger;
    }

    /// <summary>
    /// Enriches the logger with business entity context (e.g., UserId, ShortCode, etc.).
    /// </summary>
    public static ILogger WithEntity(this ILogger log, string entityType, string entityId)
    {
        return log
            .ForContext("EntityType", entityType)
            .ForContext("EntityId", entityId);
    }
}
