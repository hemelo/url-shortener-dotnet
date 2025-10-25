namespace UrlShortener.Core.Application.Interfaces;

public interface IUrlRedirectService
{
    Task<string?> ResolveUrlAsync(string hash);
    Task RecordClickAsync(string hash);
}
