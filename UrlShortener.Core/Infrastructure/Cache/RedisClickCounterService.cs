using StackExchange.Redis;

namespace UrlShortener.Core.Infrastructure.Cache;

public class RedisClickCounterService : IClickCounterService
{
    private readonly IConnectionMultiplexer _redis;

    public RedisClickCounterService(IConnectionMultiplexer redis)
    {
        _redis = redis;
    }

    public Task IncrementClickAsync(string hash)
    {
        var clicksKey = $"clicks:{hash}";
        return _redis.GetDatabase().StringIncrementAsync(clicksKey);
    }

    public async IAsyncEnumerable<(string Hash, long Count)> GetPendingClicksAsync()
    {
        var server = _redis.GetServers().First();
        await foreach (var key in server.KeysAsync(pattern: "clicks:*"))
        {
            var hash = key.ToString().Split(':').Last();
            var count = await _redis.GetDatabase().StringGetDeleteAsync(key);
            if (count.HasValue)
            {
                yield return (hash, (long)count);
            }
        }
    }

    public Task DeleteClickCounterAsync(string key)
    {
        return _redis.GetDatabase().KeyDeleteAsync(key);
    }
}
