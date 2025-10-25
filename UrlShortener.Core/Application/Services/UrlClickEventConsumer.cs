using Microsoft.EntityFrameworkCore;
using UrlShortener.Core.Domain.Events;
using UrlShortener.Core.Infrastructure.Data;
using UrlShortener.Core.Infrastructure.Messaging;

namespace UrlShortener.Core.Application.Services;

/// <summary>
/// Handles UrlClickedEvent messages from RabbitMQ and updates click counts in batches
/// </summary>
public class UrlClickEventConsumer : IEventConsumer<UrlClickedEvent>
{
    private readonly IDbContextFactory<AppDbContext> _dbContextFactory;
    private readonly ILogger<UrlClickEventConsumer> _logger;

    public UrlClickEventConsumer(
        IDbContextFactory<AppDbContext> dbContextFactory,
        ILogger<UrlClickEventConsumer> logger)
    {
        _dbContextFactory = dbContextFactory;
        _logger = logger;
    }

    public async Task HandleAsync(UrlClickedEvent @event, CancellationToken cancellationToken = default)
    {
        try
        {
            await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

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

            // Optional: Store detailed click analytics in a separate table
            // This keeps the hot path fast and allows for future analytics
            // await StoreClickAnalyticsAsync(dbContext, @event, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex,
                "Failed to process click event for hash {Hash}",
                @event.Hash);
            throw; // Re-throw to trigger RabbitMQ retry/dead-letter
        }
    }

    // Optional: Store detailed analytics
    // private async Task StoreClickAnalyticsAsync(
    //     AppDbContext dbContext,
    //     UrlClickedEvent @event,
    //     CancellationToken cancellationToken)
    // {
    //     var clickAnalytic = new ClickAnalytic
    //     {
    //         Hash = @event.Hash,
    //         IpAddress = @event.IpAddress,
    //         UserAgent = @event.UserAgent,
    //         ClickedAt = @event.ClickedAt,
    //         Referrer = @event.Referrer,
    //         Country = @event.Country,
    //         City = @event.City
    //     };
    //
    //     dbContext.ClickAnalytics.Add(clickAnalytic);
    //     await dbContext.SaveChangesAsync(cancellationToken);
    // }
}
