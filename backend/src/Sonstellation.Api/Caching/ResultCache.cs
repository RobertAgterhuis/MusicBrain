using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;
using Sonstellation.Domain.Catalog;

namespace Sonstellation.Api.Caching;

/// <summary>Slice 4.0l: configuration of <see cref="ResultCache"/> (<c>Caching__Enabled</c>, <c>Caching__SizeLimitMegabytes</c>).</summary>
public sealed record ResultCacheOptions(bool Enabled = true, int SizeLimitMegabytes = 64)
{
    /// <summary>An entry not asked for this long is dropped; entries of an older data version are never asked for again.</summary>
    public static readonly TimeSpan SlidingExpiration = TimeSpan.FromMinutes(10);
}

/// <summary>
/// Slice 4.0l: answers of the deterministic catalogue reads (neighbourhood, artist, paths, surprise), which are pure functions of the validated
/// query and the data version (NFR-02). A dedicated, size-limited <see cref="MemoryCache"/> (not the shared one): the key is the endpoint, the
/// data version and the canonical query the handler built from validated input — never raw request text — so a new data version makes every
/// older entry unreachable, and nothing personal is ever stored (only anonymous catalogue endpoints use it). Entry sizes are estimated from the
/// serialised answer; the total stays under <see cref="ResultCacheOptions.SizeLimitMegabytes"/>.
/// <para>
/// Single-flight per key: concurrent misses share one computation and its answer, cached or not. The computation runs with the token of the
/// caller that started it; if that caller gives up, the others start again rather than fail. An answer is stored only when the handler's
/// predicate says it depends on the data alone (a search stopped by its time limit is not).
/// </para>
/// </summary>
public sealed class ResultCache : IDisposable
{
    // Estimated managed size of a cached answer per byte of its UTF-8 JSON: strings are UTF-16 and objects carry headers and references.
    internal const int BytesPerJsonByte = 2;

    private readonly MemoryCache _cache;
    private readonly ConcurrentDictionary<string, Lazy<Task<object?>>> _flights = new(StringComparer.Ordinal);

    public ResultCache(ResultCacheOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        Enabled = options.Enabled;
        _cache = new MemoryCache(new MemoryCacheOptions { SizeLimit = (long)options.SizeLimitMegabytes * 1024 * 1024, TrackStatistics = true });
    }

    public bool Enabled { get; }

    /// <summary>The estimated bytes held now (for tests and diagnostics).</summary>
    public long EstimatedSize => _cache.GetCurrentStatistics()?.CurrentEstimatedSize ?? 0;

    /// <summary>
    /// The cached answer for (<paramref name="endpoint"/>, <paramref name="version"/>, <paramref name="canonicalQuery"/>), or the answer of
    /// <paramref name="compute"/>, stored when <paramref name="cacheable"/> holds. A null answer (e.g. not found) is never stored.
    /// </summary>
    public async Task<T?> GetOrComputeAsync<T>(string endpoint, DataVersion version, string canonicalQuery, Func<CancellationToken, Task<T?>> compute,
        Func<T, bool> cacheable, CancellationToken cancellationToken)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(compute);
        ArgumentNullException.ThrowIfNull(cacheable);
        if (!Enabled) return await compute(cancellationToken).ConfigureAwait(false);

        var key = $"{endpoint}\n{version.Value}\n{canonicalQuery}";
        while (true)
        {
            if (_cache.TryGetValue(key, out var hit) && hit is T cached) return cached;
            var flight = _flights.GetOrAdd(key, k => new Lazy<Task<object?>>(() => RunAsync(k, compute, cacheable, cancellationToken)));
            try
            {
                return (T?)await flight.Value.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                // The caller that started the computation gave up; this one still wants the answer, so it starts again.
            }
        }
    }

    private async Task<object?> RunAsync<T>(string key, Func<CancellationToken, Task<T?>> compute, Func<T, bool> cacheable, CancellationToken cancellationToken)
        where T : class
    {
        try
        {
            var value = await compute(cancellationToken).ConfigureAwait(false);
            if (value is not null && cacheable(value))
            {
                var size = (long)JsonSerializer.SerializeToUtf8Bytes(value).Length * BytesPerJsonByte;
                _cache.Set(key, value, new MemoryCacheEntryOptions { Size = size, SlidingExpiration = ResultCacheOptions.SlidingExpiration });
            }

            return value;
        }
        finally
        {
            _flights.TryRemove(key, out _);
        }
    }

    public void Dispose() => _cache.Dispose();
}
