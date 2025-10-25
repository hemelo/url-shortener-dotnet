namespace UrlShortener.Core.Infrastructure.Cache;

public interface IClickCounterService
{
    Task IncrementClickAsync(string hash);
    IAsyncEnumerable<(string Hash, long Count)> GetPendingClicksAsync();
    Task DeleteClickCounterAsync(string key);
}
