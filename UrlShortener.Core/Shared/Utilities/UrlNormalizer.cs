using System.Text;
using System.Text.RegularExpressions;

namespace UrlShortener.Core.Shared.Utilities;

public static class UrlNormalizer
{
    public static bool TryNormalize(string input, out string normalized, out string? error)
    {
        normalized = "";
        error = null;

        if (!Uri.TryCreate(input, UriKind.Absolute, out var uri))
        {
            error = "invalid URL";
            return false;
        }

        var builder = new UriBuilder(uri);
        builder.Host = builder.Host.ToLowerInvariant();

        if ((builder.Scheme == "http" && builder.Port == 80) ||
            (builder.Scheme == "https" && builder.Port == 443))
        {
            builder.Port = -1;
        }

        var path = Regex.Replace(builder.Path ?? "/", "/{2,}", "/");
        if (path != "/" && path.EndsWith('/'))
        {
            path = path.TrimEnd('/');
        }
        builder.Path = path;

        // Sort query parameters
        var q = System.Web.HttpUtility.ParseQueryString(builder.Query ?? "");
        var keys = q.AllKeys.Where(k => k != null).OrderBy(k => k, StringComparer.Ordinal).ToList();
        var sb = new StringBuilder();

        foreach (var k in keys)
        {
            foreach (var v in q.GetValues(k!)!)
            {
                sb.Append(sb.Length == 0 ? "" : "&")
                    .Append(Uri.EscapeDataString(k!))
                    .Append("=")
                    .Append(Uri.EscapeDataString(v));
            }
        }

        builder.Query = sb.ToString();
        builder.Fragment = ""; // Drop fragment

        normalized = builder.Uri.ToString();
        return true;
    }
}
