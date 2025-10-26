using System.Diagnostics;
using StackExchange.Redis;

namespace UrlShortener.Core.Infrastructure.Cache;

public class RedisCacheService : ICacheService
{
    private readonly IConnectionMultiplexer _redis;
    private readonly ILogger<RedisCacheService> _logger;

    public RedisCacheService(IConnectionMultiplexer redis, ILogger<RedisCacheService> logger)
    {
        _redis = redis;
        _logger = logger;
    }

    public async Task<(string? Target, bool IsFresh)> GetAsync(string key)
    {
        var stopwatch = Stopwatch.StartNew();

        try
        {
            var raw = await _redis.GetDatabase().StringGetAsync(key);

            if (raw.IsNullOrEmpty)
            {
                _logger.LogInformation(
                    "Cache miss for key {CacheKey} after {DurationMs}ms",
                    key, stopwatch.ElapsedMilliseconds);
                return (null, false);
            }

            var parts = raw.ToString().Split('|', 3); // Format: target|soft|hard
            var doc = new CacheDocument(parts[0], long.Parse(parts[1]), long.Parse(parts[2]));
            var isFresh = doc.IsFresh;

            _logger.LogInformation(
                "Cache hit for key {CacheKey}, IsFresh: {IsFresh}, Target: {Target}, Duration: {DurationMs}ms",
                key, isFresh, doc.Target, stopwatch.ElapsedMilliseconds);

            return (doc.Target, isFresh);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex,
                "Error retrieving cache entry for key {CacheKey} after {DurationMs}ms",
                key, stopwatch.ElapsedMilliseconds);
            throw;
        }
    }

    public async Task SetAsync(string key, string target, TimeSpan softTtl, TimeSpan hardTtl)
    {
        var stopwatch = Stopwatch.StartNew();

        try
        {
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var jitterSoft = CalculateJitter(softTtl);
            var jitterHard = CalculateJitter(hardTtl);
            var soft = now + (long)softTtl.TotalSeconds + jitterSoft;
            var hard = now + (long)hardTtl.TotalSeconds + jitterHard;
            var val = $"{target}|{soft}|{hard}";
            var actualTtl = hardTtl + TimeSpan.FromSeconds(60);

            await _redis.GetDatabase().StringSetAsync(key, val, actualTtl);

            _logger.LogInformation(
                "Cache entry set for key {CacheKey}, Target: {Target}, SoftTTL: {SoftTtlSeconds}s, " +
                "HardTTL: {HardTtlSeconds}s, JitterSoft: {JitterSoft}s, JitterHard: {JitterHard}s, Duration: {DurationMs}ms",
                key, target, softTtl.TotalSeconds, hardTtl.TotalSeconds, jitterSoft, jitterHard, stopwatch.ElapsedMilliseconds);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex,
                "Error setting cache entry for key {CacheKey}, Target: {Target} after {DurationMs}ms",
                key, target, stopwatch.ElapsedMilliseconds);
            throw;
        }
    }

    public async Task<bool> AcquireLockAsync(string key, int ttlSeconds)
    {
        var stopwatch = Stopwatch.StartNew();

        try
        {
            var acquired = await _redis.GetDatabase()
                .StringSetAsync(key, "1", TimeSpan.FromSeconds(ttlSeconds), When.NotExists);

            if (acquired)
            {
                _logger.LogDebug(
                    "Lock acquired for key {LockKey}, TTL: {TtlSeconds}s, Duration: {DurationMs}ms",
                    key, ttlSeconds, stopwatch.ElapsedMilliseconds);
            }
            else
            {
                _logger.LogDebug(
                    "Lock already held for key {LockKey}, failed to acquire after {DurationMs}ms",
                    key, stopwatch.ElapsedMilliseconds);
            }

            return acquired;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex,
                "Error acquiring lock for key {LockKey} after {DurationMs}ms",
                key, stopwatch.ElapsedMilliseconds);
            throw;
        }
    }

    public async Task ReleaseLockAsync(string key)
    {
        var stopwatch = Stopwatch.StartNew();

        try
        {
            var deleted = await _redis.GetDatabase().KeyDeleteAsync(key);

            _logger.LogDebug(
                "Lock released for key {LockKey}, Deleted: {WasDeleted}, Duration: {DurationMs}ms",
                key, deleted, stopwatch.ElapsedMilliseconds);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex,
                "Error releasing lock for key {LockKey} after {DurationMs}ms",
                key, stopwatch.ElapsedMilliseconds);
            throw;
        }
    }

    public async Task<string?> TryRefreshAsync(string lockKey, Func<Task<string?>> refresh)
    {
        var stopwatch = Stopwatch.StartNew();
        _logger.LogDebug("Attempting cache refresh with lock {LockKey}", lockKey);

        if (await AcquireLockAsync(lockKey, 5))
        {
            try
            {
                _logger.LogInformation("Starting refresh operation for lock {LockKey}", lockKey);
                var result = await refresh();

                _logger.LogInformation(
                    "Refresh operation completed for lock {LockKey}, Success: {HasResult}, Duration: {DurationMs}ms",
                    lockKey, result != null, stopwatch.ElapsedMilliseconds);

                return result;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex,
                    "Error during refresh operation for lock {LockKey} after {DurationMs}ms",
                    lockKey, stopwatch.ElapsedMilliseconds);
                throw;
            }
            finally
            {
                await ReleaseLockAsync(lockKey);
            }
        }

        _logger.LogDebug(
            "Could not acquire lock {LockKey} for refresh, another process is refreshing. Duration: {DurationMs}ms",
            lockKey, stopwatch.ElapsedMilliseconds);
        return null;
    }

    private static int CalculateJitter(TimeSpan ttl)
    {
        return Random.Shared.Next(-(int)(ttl.TotalSeconds * 0.2), (int)(ttl.TotalSeconds * 0.2));
    }

    private record CacheDocument(string Target, long SoftExpUnix, long HardExpUnix)
    {
        public bool IsFresh => DateTimeOffset.UtcNow.ToUnixTimeSeconds() < SoftExpUnix;
    }
}
