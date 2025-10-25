using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using UrlShortener.Core.Application.DTOs;
using UrlShortener.Core.Application.Interfaces;
using UrlShortener.Core.Domain.Entities;
using UrlShortener.Core.Infrastructure.Data;
using UrlShortener.Core.Shared.Utilities;

namespace UrlShortener.Core.Application.Services;

public class UrlShortenerService : IUrlShortenerService
{
    private readonly AppDbContext _dbContext;
    private readonly IConfiguration _configuration;
    private readonly ILogger<UrlShortenerService> _logger;

    public UrlShortenerService(
        AppDbContext dbContext,
        IConfiguration configuration,
        ILogger<UrlShortenerService> logger)
    {
        _dbContext = dbContext;
        _configuration = configuration;
        _logger = logger;
    }

    public async Task<(UrlCreateResponse? Response, ErrorResponse? Error)> CreateShortUrlAsync(
        UrlCreateRequest request,
        string userId)
    {
        var shortDomain = _configuration["ShortDomain"] ?? "https://sho.rt";

        // Normalize URL to ensure one mapping
        if (!UrlNormalizer.TryNormalize(request.LongUrl, out var normalized, out var error))
        {
            return (null, new ErrorResponse(error!));
        }

        // Fast path: check existing
        var existing = await _dbContext.Urls
            .AsNoTracking()
            .FirstOrDefaultAsync(u => u.LongUrlNorm == normalized);

        if (existing is not null)
        {
            return (new UrlCreateResponse($"{shortDomain}/{existing.HashValue}"), null);
        }

        // New: allocate id (sequence) → Base62(7)
        var entity = new UrlEntity
        {
            LongUrl = request.LongUrl,
            LongUrlNorm = normalized,
            CreatedBy = userId,
            CreatedAt = DateTimeOffset.UtcNow
        };

        _dbContext.Urls.Add(entity);

        try
        {
            await _dbContext.SaveChangesAsync(); // Gets entity.Id from sequence
            entity.HashValue = Base62Encoder.Encode(entity.Id).PadLeft(7, '0');
            await _dbContext.SaveChangesAsync();

            _logger.LogInformation("Created short {Hash} for {Url} by {User}",
                entity.HashValue, normalized, userId);

            return (new UrlCreateResponse($"{shortDomain}/{entity.HashValue}"), null);
        }
        catch (DbUpdateException)
        {
            // Race: someone else inserted the same normalized URL
            var winner = await _dbContext.Urls
                .AsNoTracking()
                .FirstOrDefaultAsync(u => u.LongUrlNorm == normalized);

            if (winner is not null)
            {
                return (new UrlCreateResponse($"{shortDomain}/{winner.HashValue}"), null);
            }

            throw;
        }
    }

    public async Task<string?> GetLongUrlAsync(string hash)
    {
        var entity = await _dbContext.Urls
            .AsNoTracking()
            .FirstOrDefaultAsync(u => u.HashValue == hash);

        return entity?.LongUrl;
    }
}
