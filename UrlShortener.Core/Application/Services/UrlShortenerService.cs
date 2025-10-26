using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Polly;
using UrlShortener.Core.Application.DTOs;
using UrlShortener.Core.Application.Interfaces;
using UrlShortener.Core.Infrastructure.Data;
using UrlShortener.Core.Infrastructure.Resilience;
using UrlShortener.Core.Shared.Utilities;
using UrlShortener.Messaging.Contracts.Models;

namespace UrlShortener.Core.Application.Services;

public class UrlShortenerService : IUrlShortenerService
{
    private readonly AppDbContext _dbContext;
    private readonly IConfiguration _configuration;
    private readonly ILogger<UrlShortenerService> _logger;
    private readonly ResiliencePipeline _resiliencePolicy;

    public UrlShortenerService(
        AppDbContext dbContext,
        IConfiguration configuration,
        ILogger<UrlShortenerService> logger)
    {
        _dbContext = dbContext;
        _configuration = configuration;
        _logger = logger;

        // Create resilience policy for database operations
        _resiliencePolicy = ResiliencePolicies.CreateDatabaseResiliencePolicy(logger);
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

        try
        {
            (UrlCreateResponse? Response, ErrorResponse? Error) result = default;

            await _resiliencePolicy.ExecuteAsync(async ct =>
            {
                // Check for existing URL mapping to avoid duplicates
                var existing = await _dbContext.Urls
                    .AsNoTracking()
                    .FirstOrDefaultAsync(u => u.LongUrlNorm == normalized);

                if (existing != null)
                {
                    _logger.LogInformation("Returning existing short URL for {LongUrl}", request.LongUrl);
                    result = (new UrlCreateResponse($"{shortDomain}/{existing.HashValue}"), null);
                    return;
                }

                // Generate a random ID using timestamp + random to avoid collisions
                // Using the lower 42 bits of timestamp (milliseconds since epoch) and 22 bits of randomness
                // This gives us a 64-bit ID with excellent collision resistance
                var timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                var random = Random.Shared.Next(0, 1 << 22); // 22 bits of randomness
                var id = (timestamp << 22) | (long)random;

                var hashValue = Base62Encoder.Encode(id);

                var newEntity = new UrlEntity
                {
                    Id = id,
                    HashValue = hashValue,
                    LongUrl = request.LongUrl,
                    LongUrlNorm = normalized,
                    CreatedAt = DateTimeOffset.UtcNow,
                    CreatedBy = userId,
                    ClickCount = 0
                };

                // Insert with resilience policy (already wrapped in ExecuteAsync)
                _dbContext.Urls.Add(newEntity);
                await _dbContext.SaveChangesAsync();

                _logger.LogInformation("Created short URL {Hash} for {LongUrl}", hashValue, request.LongUrl);
                result = (new UrlCreateResponse($"{shortDomain}/{hashValue}"), null);
            }, CancellationToken.None);

            return result;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to create short URL for {LongUrl}", request.LongUrl);
            return (null, new ErrorResponse("Failed to create short URL. Please try again."));
        }
    }

    public async Task<string?> GetLongUrlAsync(string hash)
    {
        string? result = null;

        await _resiliencePolicy.ExecuteAsync(async ct =>
        {
            var entity = await _dbContext.Urls
                .AsNoTracking()
                .FirstOrDefaultAsync(u => u.HashValue == hash);

            result = entity?.LongUrl;
        }, CancellationToken.None);

        return result;
    }
}
