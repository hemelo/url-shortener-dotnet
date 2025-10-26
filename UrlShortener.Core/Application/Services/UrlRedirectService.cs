using Microsoft.Extensions.Logging;
using Polly;
using UrlShortener.Core.Application.Interfaces;
using UrlShortener.Core.Infrastructure.Cache;
using UrlShortener.Core.Infrastructure.Messaging;
using UrlShortener.Core.Infrastructure.Resilience;
using UrlShortener.Core.Shared.Utilities;
using UrlShortener.Messaging.Contracts.Events;
using UrlShortener.Messaging.Contracts.Interfaces;

namespace UrlShortener.Core.Application.Services;

public class UrlRedirectService : IUrlRedirectService
{
    private readonly IUrlShortenerService _urlShortenerService;
    private readonly ICacheService _cacheService;
    private readonly IEventPublisher _eventPublisher;
    private readonly ILogger<UrlRedirectService> _logger;
    private readonly ResiliencePipeline _resiliencePolicy;

    public UrlRedirectService(
        IUrlShortenerService urlShortenerService,
        ICacheService cacheService,
        IEventPublisher eventPublisher,
        ILogger<UrlRedirectService> logger)
    {
        _urlShortenerService = urlShortenerService;
        _cacheService = cacheService;
        _eventPublisher = eventPublisher;
        _logger = logger;

        // Create resilience policy for database operations
        _resiliencePolicy = ResiliencePolicies.CreateDatabaseResiliencePolicy(logger);
    }

    public async Task<string?> ResolveUrlAsync(string hash)
    {
        if (hash.Length != 7 || !Base62Encoder.IsValid(hash))
        {
            return null;
        }

        var cacheKey = $"slug:{hash}";
        var lockKey = $"lock:{hash}";

        var cached = await _cacheService.GetAsync(cacheKey);

        // Fresh cache hit
        if (cached is { IsFresh: true, Target: not null })
        {
            return cached.Target;
        }

        // Stale-while-revalidate
        if (cached is { Target: not null, IsFresh: false })
        {
            // Refresh in background with resilience
            _ = _cacheService.TryRefreshAsync(lockKey, async () =>
            {
                string? longUrl = null;
                await _resiliencePolicy.ExecuteAsync(async ct =>
                {
                    longUrl = await _urlShortenerService.GetLongUrlAsync(hash);
                    if (longUrl != null)
                    {
                        await _cacheService.SetAsync(cacheKey, longUrl,
                            softTtl: TimeSpan.FromMinutes(30),
                            hardTtl: TimeSpan.FromHours(24));
                    }
                }, CancellationToken.None);
                return longUrl;
            });

            return cached.Target;
        }

        // Cache miss: single-flight pattern with resilience
        var lockAcquired = await _cacheService.AcquireLockAsync(lockKey, ttlSeconds: 5);

        if (lockAcquired)
        {
            try
            {
                string? longUrl = null;
                await _resiliencePolicy.ExecuteAsync(async ct =>
                {
                    longUrl = await _urlShortenerService.GetLongUrlAsync(hash);
                    if (longUrl != null)
                    {
                        await _cacheService.SetAsync(cacheKey, longUrl,
                            softTtl: TimeSpan.FromMinutes(30),
                            hardTtl: TimeSpan.FromHours(24));
                    }
                }, CancellationToken.None);
                return longUrl;
            }
            finally
            {
                await _cacheService.ReleaseLockAsync(lockKey);
            }
        }
        else
        {
            // Another request is loading; brief backoff then check again
            await Task.Delay(50);
            var retry = await _cacheService.GetAsync(cacheKey);
            return retry.Target;
        }
    }

    public Task RecordClickAsync(string hash)
    {
        // Fire-and-forget: publish click event to RabbitMQ
        // This is non-blocking and won't slow down the redirect
        // No need to await - we don't want to delay the user's redirect
        _ = Task.Run(() =>
        {
            try
            {
                _eventPublisher.Publish(new UrlClickedEvent
                {
                    Hash = hash,
                    IpAddress = "N/A", // Will be set by endpoint
                    UserAgent = "N/A", // Will be set by endpoint
                    ClickedAt = DateTimeOffset.UtcNow
                });
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to publish click event for hash {Hash}", hash);
                // Don't throw - we don't want to fail the redirect if event publishing fails
            }
        });

        return Task.CompletedTask;
    }
}
