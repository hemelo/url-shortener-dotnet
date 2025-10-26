using Microsoft.Extensions.Diagnostics.HealthChecks;
using Polly;
using RabbitMQ.Client;
using UrlShortener.Core.Infrastructure.Resilience;

namespace UrlShortener.Core.Infrastructure.Resilience.HealthChecks;

public class RabbitMqHealthCheck : IHealthCheck
{
    private readonly IConnection _connection;
    private readonly ILogger<RabbitMqHealthCheck> _logger;
    private readonly ResiliencePipeline _retryPolicy;

    public RabbitMqHealthCheck(IConnection connection, ILogger<RabbitMqHealthCheck> logger)
    {
        _connection = connection;
        _logger = logger;
        _retryPolicy = ResiliencePolicies.CreateRabbitMqRetryPolicy(logger);
    }

    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        try
        {
            return await _retryPolicy.ExecuteAsync(async ct =>
            {
                if (_connection.IsOpen)
                {
                    await using var channel = await _connection.CreateChannelAsync(cancellationToken: ct);
                    if (channel.IsOpen)
                    {
                        var data = new Dictionary<string, object>
                        {
                            { "connection", "open" },
                            { "endpoint", _connection.Endpoint.ToString() }
                        };
                        return HealthCheckResult.Healthy("RabbitMQ is healthy", data);
                    }
                }

                return HealthCheckResult.Unhealthy("RabbitMQ connection is closed");
            }, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "RabbitMQ health check failed");
            return HealthCheckResult.Unhealthy("RabbitMQ is unavailable", ex);
        }
    }
}
