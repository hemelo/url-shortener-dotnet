using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Polly;
using UrlShortener.Core.Application.DTOs;
using UrlShortener.Core.Application.Interfaces;
using UrlShortener.Core.Infrastructure.Data;
using UrlShortener.Core.Infrastructure.Resilience;
using UrlShortener.Core.Shared.Extensions;
using UrlShortener.Core.Shared.Utilities;
using UrlShortener.Messaging.Contracts.Models;

namespace UrlShortener.Core.Application.Services;

public class UrlShortenerService : IUrlShortenerService
{
    private readonly AppDbContext _dbContext;
    private readonly IConfiguration _configuration;
    private readonly ILogger<UrlShortenerService> _logger;
    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly ResiliencePipeline _resiliencePolicy;

    public UrlShortenerService(
        AppDbContext dbContext,
        IConfiguration configuration,
        ILogger<UrlShortenerService> logger,
        IHttpContextAccessor httpContextAccessor)
    {
        _dbContext = dbContext;
        _configuration = configuration;
        _logger = logger;
        _httpContextAccessor = httpContextAccessor;

        // Create resilience policy for database operations
        _resiliencePolicy = ResiliencePolicies.CreateDatabaseResiliencePolicy(logger);

        _logger.LogDebug("UrlShortenerService initialized in Development mode with enhanced logging");
    }

    public async Task<(UrlCreateResponse? Response, ErrorResponse? Error)> CreateShortUrlAsync(
        UrlCreateRequest request,
        string userId)
    {
        var correlationId = _httpContextAccessor.GetCorrelationId() ?? "N/A";
        var stopwatch = Stopwatch.StartNew();

        _logger.LogInformation(
            "Starting URL shortening for user {UserId}, CorrelationId: {CorrelationId}, URL length: {UrlLength}",
            userId, correlationId, request.LongUrl.Length);

        _logger.LogDebug(
            "[Dev] CreateShortUrl with CorrelationId {CorrelationId}: Input={{LongUrl: {LongUrl}, UserId: {UserId}}}",
            correlationId, request.LongUrl, userId);
        

        var shortDomain = _configuration["ShortDomain"] ?? "https://sho.rt";

        // Normalize URL to ensure one mapping
        _logger.LogDebug("Normalizing URL for CorrelationId {CorrelationId}", correlationId);
        if (!UrlNormalizer.TryNormalize(request.LongUrl, out var normalized, out var error))
        {
            _logger.LogWarning(
                "URL normalization failed for CorrelationId {CorrelationId}: {Error}, Original URL: {LongUrl}",
                correlationId, error, request.LongUrl);

            return (null, new ErrorResponse(error!));
        }

        _logger.LogDebug(
            "[Dev] URL normalized for CorrelationId {CorrelationId}: {Original} -> {Normalized}",
            correlationId, request.LongUrl, normalized);
    
        try
        {
            (UrlCreateResponse? Response, ErrorResponse? Error) result = default;

            await _resiliencePolicy.ExecuteAsync(async ct =>
            {
                var dbQueryStart = stopwatch.ElapsedMilliseconds;

                // Check for existing URL mapping to avoid duplicates
                var existing = await _dbContext.Urls
                    .AsNoTracking()
                    .FirstOrDefaultAsync(u => u.LongUrlNorm == normalized);

                var dbQueryDuration = stopwatch.ElapsedMilliseconds - dbQueryStart;

                if (existing != null)
                {
                    _logger.LogInformation(
                        "Duplicate URL detected: Returning existing hash {Hash}, UserId: {UserId}, " +
                        "DB Query: {DbQueryMs}ms, Total: {TotalMs}ms",
                        existing.HashValue, userId, dbQueryDuration, stopwatch.ElapsedMilliseconds);

                    _logger.LogDebug(
                        "[Dev] Existing entity: {{Id: {Id}, Hash: {Hash}, ClickCount: {ClickCount}, CreatedAt: {CreatedAt}}}",
                        existing.Id, existing.HashValue, existing.ClickCount, existing.CreatedAt);

                    result = (new UrlCreateResponse($"{shortDomain}/{existing.HashValue}"), null);
                    return;
                }

                _logger.LogDebug(
                    "No existing URL found, creating new short URL. DB Query duration: {DbQueryMs}ms",
                    dbQueryDuration);

                // Generate a random ID using timestamp + random to avoid collisions
                var timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                var random = Random.Shared.Next(0, 1 << 22); // 22 bits of randomness
                var id = (timestamp << 22) | (long)random;

                var hashValue = Base62Encoder.Encode(id);

                _logger.LogDebug(
                    "[Dev] Generated ID: {{Timestamp: {Timestamp}, Random: {Random}, CombinedId: {Id}, Base62Hash: {Hash}}}",
                    timestamp, random, id, hashValue);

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

                var insertStart = stopwatch.ElapsedMilliseconds;

                // Insert with resilience policy (already wrapped in ExecuteAsync)
                _dbContext.Urls.Add(newEntity);
                await _dbContext.SaveChangesAsync();

                var insertDuration = stopwatch.ElapsedMilliseconds - insertStart;

                _logger.LogInformation(
                    "Successfully created short URL: Hash={Hash}, UserId={UserId}, " +
                    "DB Insert: {InsertMs}ms, Total: {TotalMs}ms",
                    hashValue, userId, insertDuration, stopwatch.ElapsedMilliseconds);

                // Log to ELK with rich structured data (CorrelationId automatically included via LogContext)
                using (_logger.BeginScope(new Dictionary<string, object>
                {
                    ["Hash"] = hashValue,
                    ["UserId"] = userId,
                    ["UrlLength"] = request.LongUrl.Length,
                    ["NormalizedUrlLength"] = normalized.Length,
                    ["GeneratedId"] = id,
                    ["PerformanceMetrics"] = new
                    {
                        DbQueryMs = dbQueryDuration,
                        DbInsertMs = insertDuration,
                        TotalMs = stopwatch.ElapsedMilliseconds
                    }
                }))
                {
                    _logger.LogInformation("URL shortening completed successfully");
                }

                result = (new UrlCreateResponse($"{shortDomain}/{hashValue}"), null);
            }, CancellationToken.None);

            return result;
        }
        catch (DbUpdateException dbEx)
        {
            _logger.LogError(dbEx,
                "Database error during URL creation: {ErrorMessage}, UserId: {UserId}, " +
                "Normalized URL: {NormalizedUrl}, Duration: {DurationMs}ms",
                dbEx.Message, userId, normalized, stopwatch.ElapsedMilliseconds);

            _logger.LogDebug(
                "[Dev] DbUpdateException details: {{InnerException: {InnerException}, StackTrace: {StackTrace}}}",
                dbEx.InnerException?.Message, dbEx.StackTrace);
        
            return (null, new ErrorResponse("Failed to create short URL due to database error. Please try again."));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex,
                "Unexpected error during URL creation: {ErrorType} - {ErrorMessage}, UserId: {UserId}, Duration: {DurationMs}ms",
                ex.GetType().Name, ex.Message, userId, stopwatch.ElapsedMilliseconds);

            _logger.LogDebug(
                "[Dev] Exception details: {{Type: {ExceptionType}, StackTrace: {StackTrace}, Data: {@ExceptionData}}}",
                ex.GetType().FullName, ex.StackTrace, ex.Data);

            return (null, new ErrorResponse("Failed to create short URL. Please try again."));
        }
    }

    public async Task<string?> GetLongUrlAsync(string hash)
    {
        var correlationId = _httpContextAccessor.GetCorrelationId() ?? "N/A";
        var stopwatch = Stopwatch.StartNew();

        _logger.LogDebug("[Dev] GetLongUrlAsync called with hash: {Hash}, CorrelationId: {CorrelationId}",
            hash, correlationId);

        _logger.LogDebug("Retrieving long URL for hash {Hash}", hash);

        string? result = null;

        try
        {
            await _resiliencePolicy.ExecuteAsync(async ct =>
            {
                var dbQueryStart = stopwatch.ElapsedMilliseconds;

                var entity = await _dbContext.Urls
                    .AsNoTracking()
                    .FirstOrDefaultAsync(u => u.HashValue == hash);

                var dbQueryDuration = stopwatch.ElapsedMilliseconds - dbQueryStart;

                if (entity != null)
                {
                    _logger.LogInformation(
                        "Successfully retrieved URL for hash {Hash}: Target={Target}, ClickCount={ClickCount}, " +
                        "DB Query: {DbQueryMs}ms, Total: {TotalMs}ms",
                        hash, entity.LongUrl, entity.ClickCount, dbQueryDuration, stopwatch.ElapsedMilliseconds);

                    _logger.LogDebug(
                        "[Dev] Entity details for hash {Hash}: {{Id: {Id}, CreatedBy: {CreatedBy}, " +
                        "CreatedAt: {CreatedAt}, LongUrlNorm: {LongUrlNorm}}}",
                        hash, entity.Id, entity.CreatedBy, entity.CreatedAt, entity.LongUrlNorm);
                    
                    result = entity.LongUrl;
                }
                else
                {
                    _logger.LogWarning(
                        "No URL found for hash {Hash}, DB Query: {DbQueryMs}ms, Total: {TotalMs}ms",
                        hash, dbQueryDuration, stopwatch.ElapsedMilliseconds);

                        _logger.LogDebug(
                            "[Dev] Hash {Hash} not found in database. This could indicate an invalid " +
                            "or expired short URL", hash);
                }
            }, CancellationToken.None);

            return result;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex,
                "Error retrieving long URL for hash {Hash}: {ErrorType} - {ErrorMessage}, Duration: {DurationMs}ms",
                hash, ex.GetType().Name, ex.Message, stopwatch.ElapsedMilliseconds);
            
                _logger.LogDebug(
                    "[Dev] Exception details for GetLongUrlAsync: {{StackTrace: {StackTrace}}}",
                    ex.StackTrace);
                
            throw; // Re-throw to let resilience policy handle retries
        }
    }
}
