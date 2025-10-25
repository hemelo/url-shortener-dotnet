using Microsoft.EntityFrameworkCore;
using UrlShortener.Core.Infrastructure.Cache;
using UrlShortener.Core.Infrastructure.Data;

namespace UrlShortener.Core.BackgroundServices;

public class ClicksFlushService : BackgroundService
{
    private readonly IClickCounterService _clickCounterService;
    private readonly IDbContextFactory<AppDbContext> _dbContextFactory;
    private readonly ILogger<ClicksFlushService> _logger;

    public ClicksFlushService(
        IClickCounterService clickCounterService,
        IDbContextFactory<AppDbContext> dbContextFactory,
        ILogger<ClicksFlushService> logger)
    {
        _clickCounterService = clickCounterService;
        _dbContextFactory = dbContextFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await FlushClicksAsync(stoppingToken);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Clicks flush failed");
            }

            await Task.Delay(TimeSpan.FromSeconds(10), stoppingToken);
        }
    }

    private async Task FlushClicksAsync(CancellationToken cancellationToken)
    {
        await foreach (var (hash, count) in _clickCounterService.GetPendingClicksAsync())
        {
            await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

            var urlEntity = await dbContext.Urls
                .FirstOrDefaultAsync(u => u.HashValue == hash, cancellationToken);

            if (urlEntity is null)
            {
                continue;
            }

            urlEntity.ClickCount += count;
            await dbContext.SaveChangesAsync(cancellationToken);

            _logger.LogDebug("Flushed {Count} clicks for {Hash}", count, hash);
        }
    }
}
