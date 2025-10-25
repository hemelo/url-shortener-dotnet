using Microsoft.AspNetCore.Http;
using Serilog;
using UrlShortener.Core.Shared.Utilities;

namespace UrlShortener.Core.Shared.Extensions;

public static class SerilogHttpExtensions
{
    public static ILogger WithRequest(this ILogger log, HttpContext ctx)
    {
        var (ip, src) = ClientIpHelper.GetClientIp(ctx);
        return log
            .ForContext("client.ip", ip)
            .ForContext("client.ip_source", src)
            .ForContext("userAgent", ctx.Request.Headers.UserAgent.ToString())
            .ForContext("endpoint", ctx.Request.Path.ToString());
    }
}
