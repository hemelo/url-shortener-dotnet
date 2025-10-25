namespace UrlShortener.Core.Infrastructure.Cache;

public interface ICacheService
{
    Task<(string? Target, bool IsFresh)> GetAsync(string key);
    Task SetAsync(string key, string target, TimeSpan softTtl, TimeSpan hardTtl);
    Task<bool> AcquireLockAsync(string key, int ttlSeconds);
    Task ReleaseLockAsync(string key);
    Task<string?> TryRefreshAsync(string lockKey, Func<Task<string?>> refresh);
}
