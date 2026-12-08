using System.Collections.Concurrent;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Sonstellation.Integration.Tests;

/// <summary>
/// A local HTTP server standing in for data.metabrainz.org and data.discogs.com (ADR 0018 tests: no real downloads). Routes are keyed by path
/// and query; files honour <c>Range: bytes=N-</c> and <c>If-Range</c>, and can be cut or stalled once to test a resume.
/// </summary>
internal sealed class SourceStub : IAsyncDisposable
{
    private readonly ConcurrentDictionary<string, Func<HttpContext, Task>> _routes = new(StringComparer.Ordinal);
    private WebApplication? _app;

    public ConcurrentQueue<string> Requests { get; } = new();

    public Uri BaseUri { get; private set; } = null!;

    public async Task StartAsync()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        _app = builder.Build();
        _app.Run(async ctx =>
        {
            var key = ctx.Request.Path + ctx.Request.QueryString;
            Requests.Enqueue($"{ctx.Request.Method} {key} {ctx.Request.Headers.Range}");
            if (_routes.TryGetValue(key, out var handler)) await handler(ctx);
            else ctx.Response.StatusCode = StatusCodes.Status404NotFound;
        });
        await _app.StartAsync();
        var address = _app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        BaseUri = new Uri(address.TrimEnd('/') + "/");
    }

    public void Text(string key, string text) => _routes[key] = async ctx =>
    {
        ctx.Response.ContentType = "text/plain";
        await ctx.Response.WriteAsync(text);
    };

    public void Json(string key, string json) => _routes[key] = async ctx =>
    {
        ctx.Response.ContentType = "application/json";
        await ctx.Response.WriteAsync(json);
    };

    public void Redirect(string key, string location) => _routes[key] = ctx =>
    {
        ctx.Response.StatusCode = StatusCodes.Status302Found;
        ctx.Response.Headers.Location = location;
        return Task.CompletedTask;
    };

    /// <summary>Serves bytes with ranges. <paramref name="cutAfter"/>: the first GET sends this many bytes and drops the connection.
    /// <paramref name="stall"/>: the first GET sends half and then waits for it.</summary>
    public void File(string key, byte[] data, int? cutAfter = null, TaskCompletionSource? stall = null)
    {
        var etag = "\"" + Convert.ToHexStringLower(SHA256.HashData(data))[..16] + "\"";
        var firstGet = 1;
        _routes[key] = async ctx =>
        {
            ctx.Response.Headers.ETag = etag;
            ctx.Response.Headers.AcceptRanges = "bytes";
            long from = 0;
            var range = ctx.Request.Headers.Range.ToString();
            var ifRange = ctx.Request.Headers.IfRange.ToString();
            if (range.StartsWith("bytes=", StringComparison.Ordinal) && (ifRange.Length == 0 || ifRange == etag))
            {
                from = long.Parse(range["bytes=".Length..].TrimEnd('-'), System.Globalization.CultureInfo.InvariantCulture);
                ctx.Response.StatusCode = StatusCodes.Status206PartialContent;
                ctx.Response.Headers.ContentRange = $"bytes {from}-{data.Length - 1}/{data.Length}";
            }

            ctx.Response.ContentLength = data.Length - from;
            if (HttpMethods.IsHead(ctx.Request.Method)) return;
            var first = Interlocked.Exchange(ref firstGet, 0) == 1;
            if (first && cutAfter is { } cut)
            {
                await ctx.Response.Body.WriteAsync(data.AsMemory((int)from, cut));
                await ctx.Response.Body.FlushAsync();
                // Let the client read the flushed bytes before the reset: an immediate abort can overtake them under load, and the test
                // then sees a fresh start instead of the range request it is about.
                await Task.Delay(TimeSpan.FromMilliseconds(300));
                ctx.Abort();
                return;
            }

            if (first && stall is not null)
            {
                await ctx.Response.Body.WriteAsync(data.AsMemory((int)from, data.Length / 2));
                await ctx.Response.Body.FlushAsync();
                await stall.Task.WaitAsync(ctx.RequestAborted).ContinueWith(_ => { }, TaskScheduler.Default);
                ctx.Abort();
                return;
            }

            await ctx.Response.Body.WriteAsync(data.AsMemory((int)from));
        };
    }

    public async ValueTask DisposeAsync()
    {
        if (_app is not null) await _app.DisposeAsync();
    }
}
