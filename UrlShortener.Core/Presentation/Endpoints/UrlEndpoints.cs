using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Serilog;
using UrlShortener.Core.Application.DTOs;
using UrlShortener.Core.Application.Interfaces;
using UrlShortener.Core.Shared.Extensions;
using UrlShortener.Core.Shared.Utilities;

namespace UrlShortener.Core.Presentation.Endpoints;

public static class UrlEndpoints
{
    public static void MapUrlEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/v1/data/shorten", CreateShortUrlAsync)
            .RequireAuthorization();

        app.MapGet("/api/v1/shortUrl/{hash}", RedirectToLongUrlAsync);

        app.MapGet("/healthz", () => Results.Ok(new { status = "ok" }));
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
        HttpContext httpContext)
    {
        var (ip, _) = ClientIpHelper.GetClientIp(httpContext);
        var userAgent = httpContext.Request.Headers.UserAgent.ToString();

        var longUrl = await urlRedirectService.ResolveUrlAsync(hash);

        if (longUrl is null)
        {
            return Results.NotFound();
        }

        // Record click asynchronously
        _ = urlRedirectService.RecordClickAsync(hash);

        Log.Logger.WithRequest(httpContext)
            .Information("Redirect {Hash} to {Target} ip={Ip} ua={UserAgent}",
                hash, longUrl, ip, userAgent);

        return Results.Redirect(longUrl, permanent: false);
    }
}
