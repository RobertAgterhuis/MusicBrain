using System.Security.Cryptography;
using System.Text;
using Microsoft.Net.Http.Headers;

namespace Sonstellation.Api.Endpoints;

/// <summary>NFR-02: same data version + same request + same API build → same ETag; a matching If-None-Match answers 304 without a body.</summary>
internal static class Etag
{
    /// <summary>The API build (module version id; deterministic builds keep it for the same source), so a response shape changed by a deploy never revalidates an old body.</summary>
    private static readonly string Build = typeof(Etag).Assembly.ManifestModule.ModuleVersionId.ToString("N");

    public static string For(string dataVersion, HttpRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var key = $"{Build}|{dataVersion}|{request.Path}|{string.Join('&', request.Query.OrderBy(q => q.Key, StringComparer.Ordinal).Select(q => $"{q.Key}={q.Value}"))}";
        return "\"" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..20] + "\"";
    }

    public static bool NotModified(HttpContext context, string etag)
    {
        ArgumentNullException.ThrowIfNull(context);
        context.Response.Headers.ETag = etag;
        context.Response.Headers.CacheControl = "public, max-age=300";
        return context.Request.Headers.IfNoneMatch.Any(v => v is not null && v.Split(',').Select(s => s.Trim()).Contains(etag, StringComparer.Ordinal));
    }

    public static readonly string HeaderName = HeaderNames.ETag;
}
