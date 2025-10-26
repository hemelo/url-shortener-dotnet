using Microsoft.EntityFrameworkCore;
using Polly;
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
        await _resiliencePolicy.ExecuteAsync(async ct =>
        {
            try
            {
                await using var dbContext = await _dbContextFactory.CreateDbContextAsync(ct);

                // Use raw SQL for better performance - single UPDATE query
                var rowsAffected = await dbContext.Database.ExecuteSqlRawAsync(
                    @"UPDATE urls
                      SET click_count = click_count + 1
                      WHERE hash_value = {0}",
                    @event.Hash);

                if (rowsAffected == 0)
                {
                    _logger.LogWarning("URL with hash {Hash} not found for click event", @event.Hash);
                    return;
                }

                _logger.LogDebug(
                    "Processed click for {Hash} from {Ip} at {ClickedAt}",
                    @event.Hash, @event.IpAddress, @event.ClickedAt);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex,
                    "Failed to process click event for hash {Hash}",
                    @event.Hash);
                throw; // Re-throw to trigger retry policy
            }
        }, cancellationToken);
    }
}
