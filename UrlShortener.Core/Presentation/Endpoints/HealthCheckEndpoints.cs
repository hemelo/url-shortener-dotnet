using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using System.Text.Json;

namespace UrlShortener.Core.Presentation.Endpoints;

public static class HealthCheckEndpoints
{
    public static void MapHealthCheckEndpoints(this IEndpointRouteBuilder app)
    {
        // Basic liveness probe - checks if app is running
        app.MapHealthChecks("/health/live", new HealthCheckOptions
        {
            Predicate = _ => false, // Don't check any registered health checks
            ResponseWriter = WriteHealthCheckResponseWithLogging
        }).WithName("HealthLiveness");

        // Readiness probe - checks if app can serve traffic
        app.MapHealthChecks("/health/ready", new HealthCheckOptions
        {
            Predicate = check => check.Tags.Contains("ready"),
            ResponseWriter = WriteHealthCheckResponseWithLogging
        }).WithName("HealthReadiness");

        // Full health check - all dependencies
        app.MapHealthChecks("/health", new HealthCheckOptions
        {
            ResponseWriter = WriteHealthCheckResponseWithLogging
        }).WithName("HealthFull");
    }

    private static async Task WriteHealthCheckResponseWithLogging(HttpContext context, HealthReport report)
    {
        var logger = context.RequestServices.GetRequiredService<ILogger<HealthReport>>();
        var endpoint = context.GetEndpoint()?.DisplayName ?? context.Request.Path.ToString();

        var failedChecks = report.Entries
            .Where(e => e.Value.Status != HealthStatus.Healthy)
            .Select(e => new { e.Key, Status = e.Value.Status.ToString(), e.Value.Exception?.Message })
            .ToList();

        if (report.Status == HealthStatus.Healthy)
        {
            logger.LogInformation(
                "Health check {Endpoint} completed: {Status}, Duration: {DurationMs}ms",
                endpoint, report.Status, report.TotalDuration.TotalMilliseconds);
        }
        else
        {
            logger.LogWarning(
                "Health check {Endpoint} completed with issues: {Status}, Duration: {DurationMs}ms, Failed checks: {@FailedChecks}",
                endpoint, report.Status, report.TotalDuration.TotalMilliseconds, failedChecks);
        }

        await WriteHealthCheckResponse(context, report);
    }

    private static async Task WriteHealthCheckResponse(HttpContext context, HealthReport report)
    {
        context.Response.ContentType = "application/json";

        var response = new
        {
            status = report.Status.ToString(),
            totalDuration = report.TotalDuration.TotalMilliseconds,
            checks = report.Entries.Select(e => new
            {
                name = e.Key,
                status = e.Value.Status.ToString(),
                duration = e.Value.Duration.TotalMilliseconds,
                description = e.Value.Description,
                error = e.Value.Exception?.Message,
                data = e.Value.Data
            })
        };

        await context.Response.WriteAsync(
            JsonSerializer.Serialize(response, new JsonSerializerOptions
            {
                WriteIndented = true,
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase
            }));
    }
}
