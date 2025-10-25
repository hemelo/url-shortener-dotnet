using Microsoft.Extensions.Logging;
using UrlShortener.Core.Application.Interfaces;
using UrlShortener.Core.Infrastructure.Cache;
using UrlShortener.Core.Shared.Utilities;

namespace UrlShortener.Core.Application.Services;

public class UrlRedirectService : IUrlRedirectService
{
    private readonly IUrlShortenerService _urlShortenerService;
    private readonly ICacheService _cacheService;
    private readonly IClickCounterService _clickCounterService;
    private readonly ILogger<UrlRedirectService> _logger;

    public UrlRedirectService(
        IUrlShortenerService urlShortenerService,
        ICacheService cacheService,
        IClickCounterService clickCounterService,
        ILogger<UrlRedirectService> logger)
    {
        _urlShortenerService = urlShortenerService;
        _cacheService = cacheService;
        _clickCounterService = clickCounterService;
        _logger = logger;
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
            // Refresh in background
            _ = _cacheService.TryRefreshAsync(lockKey, async () =>
            {
                var longUrl = await _urlShortenerService.GetLongUrlAsync(hash);
                if (longUrl != null)
                {
                    await _cacheService.SetAsync(cacheKey, longUrl,
                        softTtl: TimeSpan.FromMinutes(30),
                        hardTtl: TimeSpan.FromHours(24));
                }
                return longUrl;
            });

            return cached.Target;
        }

        // Cache miss: single-flight pattern
        var lockAcquired = await _cacheService.AcquireLockAsync(lockKey, ttlSeconds: 5);

        if (lockAcquired)
        {
            try
            {
                var longUrl = await _urlShortenerService.GetLongUrlAsync(hash);
                if (longUrl != null)
                {
                    await _cacheService.SetAsync(cacheKey, longUrl,
                        softTtl: TimeSpan.FromMinutes(30),
                        hardTtl: TimeSpan.FromHours(24));
                }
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
        return _clickCounterService.IncrementClickAsync(hash);
    }
}
