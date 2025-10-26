using System.Diagnostics;
using Polly;
using UrlShortener.Core.Application.Interfaces;
using UrlShortener.Core.Infrastructure.Cache;
using UrlShortener.Core.Infrastructure.Resilience;
using UrlShortener.Core.Shared.Extensions;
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
    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly ResiliencePipeline _resiliencePolicy;

    public UrlRedirectService(
        IUrlShortenerService urlShortenerService,
        ICacheService cacheService,
        IEventPublisher eventPublisher,
        ILogger<UrlRedirectService> logger,
        IHttpContextAccessor httpContextAccessor)
    {
        _urlShortenerService = urlShortenerService;
        _cacheService = cacheService;
        _eventPublisher = eventPublisher;
        _logger = logger;
        _httpContextAccessor = httpContextAccessor;

        // Create resilience policy for database operations
        _resiliencePolicy = ResiliencePolicies.CreateDatabaseResiliencePolicy(logger);

        _logger.LogDebug("UrlRedirectService initialized in Development mode with enhanced logging");
    }

    public async Task<string?> ResolveUrlAsync(string hash)
    {
        var stopwatch = Stopwatch.StartNew();

        _logger.LogInformation("Starting URL resolution for hash {Hash}", hash);

        _logger.LogDebug("[Dev] ResolveUrlAsync called with hash: {Hash}, length: {Length}", hash, hash.Length);

        // Validate hash format
        if (hash.Length != 7 || !Base62Encoder.IsValid(hash))
        {
            _logger.LogWarning(
                "Invalid hash format for {Hash}: Length={Length}, IsValid={IsValid}, Duration: {DurationMs}ms",
                hash, hash.Length, Base62Encoder.IsValid(hash), stopwatch.ElapsedMilliseconds);
            return null;
        }

        var cacheKey = $"slug:{hash}";
        var lockKey = $"lock:{hash}";

        _logger.LogDebug("[Dev] Cache keys for hash {Hash}: CacheKey={CacheKey}, LockKey={LockKey}", hash, cacheKey, lockKey);

        var cached = await _cacheService.GetAsync(cacheKey);

        // Fresh cache hit - fast path
        if (cached is { IsFresh: true, Target: not null })
        {
            _logger.LogInformation(
                "Fresh cache hit for hash {Hash}, Target={Target}, Duration: {DurationMs}ms",
                hash, cached.Target, stopwatch.ElapsedMilliseconds);

            using (_logger.BeginScope(new Dictionary<string, object>
            {
                ["Hash"] = hash,
                ["CacheStatus"] = "FreshHit",
                ["Target"] = cached.Target,
                ["DurationMs"] = stopwatch.ElapsedMilliseconds
            }))
            {
                _logger.LogInformation("URL resolution completed via fresh cache");
            }

            return cached.Target;
        }

        // Stale-while-revalidate - return stale, refresh in background
        if (cached is { Target: not null, IsFresh: false })
        {
            _logger.LogInformation(
                "Stale cache hit for hash {Hash}, returning stale value and triggering background refresh. " +
                "Target={Target}, Duration: {DurationMs}ms",
                hash, cached.Target, stopwatch.ElapsedMilliseconds);
            
            _logger.LogDebug(
                "[Dev] Initiating stale-while-revalidate for hash {Hash}. " +
                "Client will receive immediate response while cache refreshes in background",
                hash);
                
            // Refresh in background with resilience
            _ = Task.Run(async () =>
            {
                var refreshStopwatch = Stopwatch.StartNew();
                try
                {
                    await _cacheService.TryRefreshAsync(lockKey, async () =>
                    {
                        _logger.LogDebug("Background refresh started for hash {Hash}", hash);

                        string? longUrl = null;
                        await _resiliencePolicy.ExecuteAsync(async ct =>
                        {
                            longUrl = await _urlShortenerService.GetLongUrlAsync(hash);
                            if (longUrl != null)
                            {
                                await _cacheService.SetAsync(cacheKey, longUrl,
                                    softTtl: TimeSpan.FromMinutes(30),
                                    hardTtl: TimeSpan.FromHours(24));

                                _logger.LogInformation(
                                    "Background refresh completed for hash {Hash}, Duration: {DurationMs}ms",
                                    hash, refreshStopwatch.ElapsedMilliseconds);
                            }
                            else
                            {
                                _logger.LogWarning(
                                    "Background refresh found no URL for hash {Hash}, Duration: {DurationMs}ms",
                                    hash, refreshStopwatch.ElapsedMilliseconds);
                            }
                        }, CancellationToken.None);
                        return longUrl;
                    });
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex,
                        "Background refresh failed for hash {Hash}, Duration: {DurationMs}ms",
                        hash, refreshStopwatch.ElapsedMilliseconds);
                }
            });

            return cached.Target;
        }

        // Cache miss: single-flight pattern with resilience
        _logger.LogInformation("Cache miss for hash {Hash}, attempting to acquire lock", hash);

        var lockAcquired = await _cacheService.AcquireLockAsync(lockKey, ttlSeconds: 5);

        if (lockAcquired)
        {
            _logger.LogDebug("Lock acquired for hash {Hash}, fetching from database", hash);

            try
            {
                string? longUrl = null;
                var dbFetchStart = stopwatch.ElapsedMilliseconds;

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

                var dbFetchDuration = stopwatch.ElapsedMilliseconds - dbFetchStart;

                if (longUrl != null)
                {
                    _logger.LogInformation(
                        "URL resolved from database for hash {Hash}, Target={Target}, " +
                        "DB Fetch: {DbFetchMs}ms, Total: {TotalMs}ms",
                        hash, longUrl, dbFetchDuration, stopwatch.ElapsedMilliseconds);

                    using (_logger.BeginScope(new Dictionary<string, object>
                    {
                        ["Hash"] = hash,
                        ["CacheStatus"] = "Miss",
                        ["Target"] = longUrl,
                        ["DbFetchMs"] = dbFetchDuration,
                        ["TotalMs"] = stopwatch.ElapsedMilliseconds
                    }))
                    {
                        _logger.LogInformation("URL resolution completed via database fetch");
                    }
                }
                else
                {
                    _logger.LogWarning(
                        "Hash {Hash} not found in database, Duration: {DurationMs}ms",
                        hash, stopwatch.ElapsedMilliseconds);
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
            _logger.LogDebug(
                "Lock not acquired for hash {Hash}, another request is processing. " +
                "Waiting 50ms before retry",
                hash);

            await Task.Delay(50);
            var retry = await _cacheService.GetAsync(cacheKey);

            if (retry.Target != null)
            {
                _logger.LogInformation(
                    "Retrieved URL for hash {Hash} after waiting for concurrent request, " +
                    "Target={Target}, Total Duration: {DurationMs}ms",
                    hash, retry.Target, stopwatch.ElapsedMilliseconds);
            }
            else
            {
                _logger.LogWarning(
                    "Failed to retrieve URL for hash {Hash} after waiting for concurrent request, " +
                    "Duration: {DurationMs}ms",
                    hash, stopwatch.ElapsedMilliseconds);
            }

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
