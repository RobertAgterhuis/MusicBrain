using Sonstellation.Application.Ports;
using Sonstellation.Domain.Catalog;

namespace Sonstellation.Application.Exploration;

/// <summary>
/// The catalogue's current data version, read at most once per <see cref="MaxAge"/> (slice 4.0l). The version changes only when an import
/// finishes, yet every catalogue request needs it for its ETag; without this each request read it again, some twice. One refresh at a time
/// (single-flight): callers that find the value expired share the read already under way. A failed read is not kept, so the next caller retries.
/// A new version is seen at most <see cref="MaxAge"/> after the import committed.
/// </summary>
public sealed class CatalogDataVersion(IDataVersionSource source, TimeProvider time)
{
    public static readonly TimeSpan MaxAge = TimeSpan.FromSeconds(5);

    private readonly Lock _lock = new();
    private DataVersion? _value;
    private long _readAt;
    private Task<DataVersion>? _refresh;

    public Task<DataVersion> GetAsync(CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            if (_value is { } value && time.GetElapsedTime(_readAt) < MaxAge) return Task.FromResult(value);
            _refresh ??= RefreshAsync();
            return _refresh.WaitAsync(cancellationToken);
        }
    }

    // The shared read is not tied to one caller's token: a caller that gives up stops waiting, the others still get the answer.
    private async Task<DataVersion> RefreshAsync()
    {
        await Task.Yield(); // so _refresh is set before this can finish and clear it
        try
        {
            var started = time.GetTimestamp();
            var value = await source.ReadDataVersionAsync(CancellationToken.None).ConfigureAwait(false);
            lock (_lock)
            {
                _value = value;
                _readAt = started;
            }

            return value;
        }
        finally
        {
            lock (_lock) _refresh = null;
        }
    }
}
