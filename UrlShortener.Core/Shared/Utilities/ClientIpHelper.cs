using Microsoft.AspNetCore.Http;

namespace UrlShortener.Core.Shared.Utilities;

public static class ClientIpHelper
{
    public static (string? ip, string? source) GetClientIp(HttpContext context)
    {
        var forwardedFor = context.Request.Headers["X-Forwarded-For"].FirstOrDefault();
        return (forwardedFor ?? context.Connection.RemoteIpAddress?.ToString(),
                forwardedFor is not null ? "xff" : "direct");
    }
}
