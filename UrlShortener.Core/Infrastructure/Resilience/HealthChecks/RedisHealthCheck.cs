using Microsoft.Extensions.Diagnostics.HealthChecks;
using Polly;
using StackExchange.Redis;
using UrlShortener.Core.Infrastructure.Resilience;

namespace UrlShortener.Core.Infrastructure.Resilience.HealthChecks;

public class RedisHealthCheck : IHealthCheck
{
    private readonly IConnectionMultiplexer _redis;
    private readonly ILogger<RedisHealthCheck> _logger;
    private readonly IAsyncPolicy _retryPolicy;

    public RedisHealthCheck(IConnectionMultiplexer redis, ILogger<RedisHealthCheck> logger)
    {
        _redis = redis;
        _logger = logger;

        // Light retry policy for health checks
        _retryPolicy = Policy
            .Handle<Exception>()
            .WaitAndRetryAsync(
                retryCount: 2,
                sleepDurationProvider: retryAttempt => TimeSpan.FromMilliseconds(100 * retryAttempt),
                onRetry: (ex, delay, retry, ctx) =>
                {
                    logger.LogWarning(ex, "Redis health check retry {Retry}", retry);
                });
    }

    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        try
        {
            return await _retryPolicy.ExecuteAsync(async () =>
            {
                var db = _redis.GetDatabase();
                var ping = await db.PingAsync();

                var data = new Dictionary<string, object>
                {
                    { "ping", ping.TotalMilliseconds },
                    { "connected", _redis.IsConnected }
                };

                if (ping.TotalMilliseconds < 100)
                {
                    return HealthCheckResult.Healthy("Redis is healthy", data);
                }

                if (ping.TotalMilliseconds < 500)
                {
                    return HealthCheckResult.Degraded("Redis is slow", data: data);
                }

                return HealthCheckResult.Unhealthy("Redis is very slow", data: data);
            });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Redis health check failed");
            return HealthCheckResult.Unhealthy("Redis is unavailable", ex);
        }
    }
}
