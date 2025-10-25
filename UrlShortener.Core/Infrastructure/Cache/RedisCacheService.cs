using StackExchange.Redis;

namespace UrlShortener.Core.Infrastructure.Cache;

public class RedisCacheService : ICacheService
{
    private readonly IConnectionMultiplexer _redis;

    public RedisCacheService(IConnectionMultiplexer redis)
    {
        _redis = redis;
    }

    public async Task<(string? Target, bool IsFresh)> GetAsync(string key)
    {
        var raw = await _redis.GetDatabase().StringGetAsync(key);
        if (raw.IsNullOrEmpty) return (null, false);

        var parts = raw.ToString().Split('|', 3); // Format: target|soft|hard
        var doc = new CacheDocument(parts[0], long.Parse(parts[1]), long.Parse(parts[2]));
        return (doc.Target, doc.IsFresh);
    }

    public async Task SetAsync(string key, string target, TimeSpan softTtl, TimeSpan hardTtl)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var soft = now + (long)softTtl.TotalSeconds + CalculateJitter(softTtl);
        var hard = now + (long)hardTtl.TotalSeconds + CalculateJitter(hardTtl);
        var val = $"{target}|{soft}|{hard}";
        await _redis.GetDatabase().StringSetAsync(key, val, hardTtl + TimeSpan.FromSeconds(60));
    }

    public async Task<bool> AcquireLockAsync(string key, int ttlSeconds)
    {
        return await _redis.GetDatabase()
            .StringSetAsync(key, "1", TimeSpan.FromSeconds(ttlSeconds), When.NotExists);
    }

    public Task ReleaseLockAsync(string key)
    {
        return _redis.GetDatabase().KeyDeleteAsync(key);
    }

    public async Task<string?> TryRefreshAsync(string lockKey, Func<Task<string?>> refresh)
    {
        if (await AcquireLockAsync(lockKey, 5))
        {
            try
            {
                return await refresh();
            }
            finally
            {
                await ReleaseLockAsync(lockKey);
            }
        }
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
