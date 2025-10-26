using Microsoft.EntityFrameworkCore;
using Polly;
using Serilog.Context;
using UrlShortener.Consumers.Infrastructure.Resilience;
using UrlShortener.Messaging.Contracts.Events;
using UrlShortener.Messaging.Contracts.Interfaces;

namespace UrlShortener.Consumers.Consumers;

/// <summary>
/// Resilient consumer with retry policy, circuit breaker, and timeout
/// Handles UrlClickedEvent messages from RabbitMQ and updates click counts
/// </summary>
public class UrlClickEventConsumer : IEventConsumer<UrlClickedEvent>
{
    private readonly IDbContextFactory<Infrastructure.Data.AppDbContext> _dbContextFactory;
    private readonly ILogger<UrlClickEventConsumer> _logger;
    private readonly ResiliencePipeline _resiliencePolicy;

    public UrlClickEventConsumer(
        IDbContextFactory<Infrastructure.Data.AppDbContext> dbContextFactory,
        ILogger<UrlClickEventConsumer> logger)
    {
        _dbContextFactory = dbContextFactory;
        _logger = logger;

        // Wrap: Retry -> Circuit Breaker -> Timeout
        _resiliencePolicy = ResiliencePolicies.CreateDatabaseResiliencePolicy(logger);
    }

    public async Task HandleAsync(UrlClickedEvent @event, CancellationToken cancellationToken = default)
    {
        // Push correlation ID to Serilog LogContext for distributed tracing
        using var correlationIdContext = !string.IsNullOrWhiteSpace(@event.CorrelationId)
            ? LogContext.PushProperty("CorrelationId", @event.CorrelationId)
            : null;

        _logger.LogInformation(
            "Received click event for {Hash} from {IpAddress}, CorrelationId: {CorrelationId}",
            @event.Hash, @event.IpAddress, @event.CorrelationId ?? "N/A");

        await _resiliencePolicy.ExecuteAsync(async ct =>
        {
            try
            {
                var startTime = DateTimeOffset.UtcNow;
                await using var dbContext = await _dbContextFactory.CreateDbContextAsync(ct);

                // Use raw SQL for better performance - single UPDATE query
                var rowsAffected = await dbContext.Database.ExecuteSqlRawAsync(
                    @"UPDATE urls
                      SET click_count = click_count + 1
                      WHERE hash_value = {0}",
                    @event.Hash);

                var duration = (DateTimeOffset.UtcNow - startTime).TotalMilliseconds;

                if (rowsAffected == 0)
                {
                    _logger.LogWarning(
                        "URL with hash {Hash} not found for click event. Duration: {DurationMs}ms",
                        @event.Hash, duration);
                    return;
                }

                _logger.LogInformation(
                    "Successfully processed click for {Hash} from {IpAddress}, UserAgent: {UserAgent}, " +
                    "Referrer: {Referrer}, Duration: {DurationMs}ms",
                    @event.Hash, @event.IpAddress, @event.UserAgent, @event.Referrer ?? "N/A", duration);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex,
                    "Failed to process click event for hash {Hash} from {IpAddress}",
                    @event.Hash, @event.IpAddress);
                throw; // Re-throw to trigger retry policy
            }
        }, cancellationToken);
    }
}
