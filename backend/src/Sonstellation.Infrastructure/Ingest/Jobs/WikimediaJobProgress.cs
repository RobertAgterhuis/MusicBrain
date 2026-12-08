using System.Globalization;
using Sonstellation.Application.Ports;
using Sonstellation.Infrastructure.Ingest.Wikimedia;

namespace Sonstellation.Infrastructure.Ingest.Jobs;

/// <summary>
/// Shows a Wikimedia fetch on its download job (the owner's install: 32 minutes on step <c>fetch</c> with nothing moving, and the counts
/// only in the container's log). Each phase is a step — <c>wikimedia:influences</c>, <c>wikimedia:sitelinks</c>, <c>wikimedia:texts</c> —
/// with its counter in the job's done/total pair (artists asked, pages asked: things, not bytes — the web tier knows these steps count
/// items) and the artists of the fetch in <c>rows</c>. A phase's first and last position are always written, the ones between at most
/// once per <see cref="Interval"/>: fifteen thousand pages are not fifteen thousand updates of the job row. When a phase ends, what it
/// found goes to the job log.
/// </summary>
internal sealed class WikimediaJobProgress(IJobLease lease, int artists, TimeProvider time)
{
    internal static readonly TimeSpan Interval = TimeSpan.FromSeconds(2);

    private WikimediaFetchPhase? _phase;
    private int _written = -1;
    private long _writtenAt;

    public static string StepOf(WikimediaFetchPhase phase) => phase switch
    {
        WikimediaFetchPhase.Influences => "wikimedia:influences",
        WikimediaFetchPhase.SiteLinks => "wikimedia:sitelinks",
        WikimediaFetchPhase.Texts => "wikimedia:texts",
        _ => throw new ArgumentOutOfRangeException(nameof(phase), phase, null),
    };

    public async Task ReportAsync(WikimediaFetchReport report, CancellationToken cancellationToken)
    {
        if (report.Found is { } found)
        {
            await lease.LogAsync(JobLogLevel.Info, Found(report.Phase, found, report.Done), cancellationToken).ConfigureAwait(false);
            return;
        }

        var first = _phase != report.Phase;
        var last = report.Done == report.Total;
        if (!first && report.Done == _written) return;
        if (!first && !last && time.GetElapsedTime(_writtenAt) < Interval) return;
        _phase = report.Phase;
        _written = report.Done;
        _writtenAt = time.GetTimestamp();
        await lease.ReportAsync(new JobProgress(StepOf(report.Phase), report.Done, report.Total, artists), cancellationToken).ConfigureAwait(false);
    }

    private static string Found(WikimediaFetchPhase phase, int found, int asked) => phase switch
    {
        WikimediaFetchPhase.Influences => string.Create(CultureInfo.InvariantCulture, $"Wikidata: {found} influences between artists."),
        WikimediaFetchPhase.SiteLinks => string.Create(CultureInfo.InvariantCulture, $"Wikidata: {found} Wikipedia pages for {asked} artists."),
        _ => string.Create(CultureInfo.InvariantCulture, $"Wikipedia: {found} texts from {asked} pages."),
    };
}
