using Microsoft.Extensions.Diagnostics.HealthChecks;
using Polly;
using StackExchange.Redis;
using UrlShortener.Core.Infrastructure.Resilience;

namespace UrlShortener.Core.Infrastructure.Resilience.HealthChecks;

public class RedisHealthCheck : IHealthCheck
{
    private readonly IConnectionMultiplexer _redis;
    private readonly ILogger<RedisHealthCheck> _logger;
    private readonly ResiliencePipeline _retryPolicy;

    public RedisHealthCheck(IConnectionMultiplexer redis, ILogger<RedisHealthCheck> logger)
    {
        _redis = redis;
        _logger = logger;

        // Light retry policy for health checks
        _retryPolicy = new ResiliencePipelineBuilder()
            .AddRetry(new Polly.Retry.RetryStrategyOptions
            {
                ShouldHandle = new PredicateBuilder().Handle<Exception>(),
                MaxRetryAttempts = 2,
                Delay = TimeSpan.FromMilliseconds(100),
                OnRetry = args =>
                {
                    logger.LogWarning(args.Outcome.Exception, "Redis health check retry {Retry}", args.AttemptNumber);
                    return ValueTask.CompletedTask;
                }
            })
            .Build();
    }

    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        try
        {
            return await _retryPolicy.ExecuteAsync(async ct =>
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
            }, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Redis health check failed");
            return HealthCheckResult.Unhealthy("Redis is unavailable", ex);
        }
    }
}
