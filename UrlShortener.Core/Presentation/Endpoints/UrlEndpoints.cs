using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Serilog;
using UrlShortener.Core.Application.DTOs;
using UrlShortener.Core.Application.Interfaces;
using UrlShortener.Core.Infrastructure.Messaging;
using UrlShortener.Core.Shared.Extensions;
using UrlShortener.Core.Shared.Utilities;
using UrlShortener.Messaging.Contracts.Events;
using UrlShortener.Messaging.Contracts.Interfaces;

namespace UrlShortener.Core.Presentation.Endpoints;

public static class UrlEndpoints
{
    public static void MapUrlEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/v1/data/shorten", CreateShortUrlAsync)
            .RequireAuthorization();

        app.MapGet("/api/v1/shortUrl/{hash}", RedirectToLongUrlAsync);
    }

    private static async Task<IResult> CreateShortUrlAsync(
        UrlCreateRequest request,
        IUrlShortenerService urlShortenerService,
        HttpContext httpContext)
    {
        var userId = httpContext.User?.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? "anon";

        var (response, error) = await urlShortenerService.CreateShortUrlAsync(request, userId);

        if (error is not null)
        {
            return Results.BadRequest(error);
        }

        Log.Logger.WithRequest(httpContext)
            .Information("Created short URL for user {UserId}", userId);

        return Results.Ok(response);
    }

    private static async Task<IResult> RedirectToLongUrlAsync(
        string hash,
        IUrlRedirectService urlRedirectService,
        IEventPublisher eventPublisher,
        HttpContext httpContext)
    {
        var (ip, _) = ClientIpHelper.GetClientIp(httpContext);
        var userAgent = httpContext.Request.Headers.UserAgent.ToString();

        var longUrl = await urlRedirectService.ResolveUrlAsync(hash);

        if (longUrl is null)
        {
            return Results.NotFound();
        }

        // Get correlation ID for distributed tracing
        var correlationId = httpContext.GetCorrelationId();

        // Publish click event asynchronously - fire and forget
        // This is extremely fast and won't block the redirect
        _ = Task.Run(() =>
        {
            eventPublisher.Publish(new UrlClickedEvent
            {
                Hash = hash,
                IpAddress = ip ?? "unknown",
                UserAgent = userAgent,
                ClickedAt = DateTimeOffset.UtcNow,
                Referrer = httpContext.Request.Headers.Referer.ToString(),
                CorrelationId = correlationId
            });
        });

        Log.Logger.WithRequest(httpContext)
            .Information("Redirect {Hash} to {Target} ip={Ip} ua={UserAgent}",
                hash, longUrl, ip, userAgent);

        return Results.Redirect(longUrl, permanent: false);
    }
}
