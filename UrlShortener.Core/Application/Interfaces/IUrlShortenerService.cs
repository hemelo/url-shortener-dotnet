using UrlShortener.Core.Application.DTOs;

namespace UrlShortener.Core.Application.Interfaces;

public interface IUrlShortenerService
{
    Task<(UrlCreateResponse? Response, ErrorResponse? Error)> CreateShortUrlAsync(
        UrlCreateRequest request,
        string userId);

    Task<string?> GetLongUrlAsync(string hash);
}
