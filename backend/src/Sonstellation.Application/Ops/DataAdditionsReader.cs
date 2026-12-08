using Sonstellation.Application.Ports;
using Sonstellation.Domain.Ops;

namespace Sonstellation.Application.Ops;

/// <summary>
/// D-56: which sources are still being added (rule data-additions-v1), for the notice every visitor sees while Wikimedia or Discogs are
/// imported after setup was finished. Names only — no job, no progress, no error. Empty until setup is completed (before that every page is
/// the setup screen). Asked by every page view, so the answer is kept for <see cref="MaxAge"/> and read by one caller at a time; it is a
/// state of the job queue, not of the catalogue, and therefore never goes into the result cache that is keyed by the data version.
/// </summary>
public sealed class DataAdditionsReader(InstallationPhaseCache phase, IJobQueue queue, IOpsStatusStore status, TimeProvider time)
{
    public static readonly TimeSpan MaxAge = TimeSpan.FromSeconds(5);

    private readonly Lock _lock = new();
    private IReadOnlyList<DataSource>? _value;
    private long _readAt;
    private Task<IReadOnlyList<DataSource>>? _refresh;

    public async Task<IReadOnlyList<DataSource>> GetAsync(CancellationToken cancellationToken)
    {
        // Not kept: the moment setup is finished the answer changes, and after that the phase costs no read (InstallationPhaseCache).
        if (await phase.GetAsync(cancellationToken).ConfigureAwait(false) != InstallationPhase.Completed) return [];
        return await SharedAsync(cancellationToken).ConfigureAwait(false);
    }

    private Task<IReadOnlyList<DataSource>> SharedAsync(CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            if (_value is { } value && time.GetElapsedTime(_readAt) < MaxAge) return Task.FromResult(value);
            _refresh ??= RefreshAsync();
            return _refresh.WaitAsync(cancellationToken);
        }
    }

    // The shared read is not tied to one caller's token: a caller that gives up stops waiting, the others still get the answer.
    private async Task<IReadOnlyList<DataSource>> RefreshAsync()
    {
        await Task.Yield(); // so _refresh is set before this can finish and clear it
        try
        {
            var started = time.GetTimestamp();
            var value = await ReadAsync().ConfigureAwait(false);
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

    private async Task<IReadOnlyList<DataSource>> ReadAsync()
    {
        var jobs = await queue.ListUnfinishedAsync(JobLane.Data, CancellationToken.None).ConfigureAwait(false);
        // Nothing queued or running is the usual answer: then the installed releases need not be read at all.
        if (jobs.Count == 0) return [];
        var installed = await status.GetInstalledAsync(CancellationToken.None).ConfigureAwait(false);
        return DataAdditions.Pending(jobs.Select(j => (j.Kind, j.Source, j.State)), [.. installed.Select(i => i.Source)]);
    }
}
