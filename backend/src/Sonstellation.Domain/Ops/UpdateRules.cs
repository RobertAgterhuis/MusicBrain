using System.Globalization;
using System.Text.RegularExpressions;

namespace Sonstellation.Domain.Ops;

/// <summary>What the admin screen says about one source (D-53).</summary>
public enum UpdateAdvice
{
    /// <summary>Nothing of this source was ever imported.</summary>
    NotInstalled,

    /// <summary>The installed release is the newest one known (or, for Wikimedia, fetched less than 30 days ago).</summary>
    UpToDate,

    /// <summary>A newer release is published (or the Wikimedia texts are 30 days old or more).</summary>
    UpdateAvailable,

    /// <summary>No successful check yet: whether a newer release exists is not known.</summary>
    Unknown,
}

/// <summary>
/// Rule <c>source-release-v1</c> (slice 4.3, D-53): how a source names its releases, and when the published one is newer than the installed one.
/// <list type="bullet">
/// <item>MusicBrainz names a dump folder <c>YYYYMMDD-HHMMSS</c>; the import records the dump's <c>TIMESTAMP</c>
/// (<c>2026-12-02 00:22:34.348957+00 (schema 31)</c>), which is a second or so later than its folder name. A published dump is newer when it is
/// more than <see cref="MusicBrainzTolerance"/> later than the installed one; dumps appear days apart, so the tolerance never hides one.</item>
/// <item>Discogs names a month's dump <c>YYYYMMDD</c>, the same in the folder and in the import; newer means a later date.</item>
/// <item>Wikimedia publishes no versioned dump: its texts are fetched through the API. A refresh is advised once the last fetch is
/// <see cref="WikimediaRefreshAfter"/> old.</item>
/// </list>
/// </summary>
public static partial class SourceReleases
{
    public const string Version = "source-release-v1";

    public static readonly TimeSpan MusicBrainzTolerance = TimeSpan.FromHours(1);

    public static readonly TimeSpan WikimediaRefreshAfter = TimeSpan.FromDays(30);

    /// <summary>
    /// When a release was published, from its name as the source's folder or the import records it; null for a name this rule does not know
    /// (and always for Wikimedia, which has no release names).
    /// </summary>
    public static DateTimeOffset? ReleasedAt(DataSource source, string? name)
    {
        if (name is null) return null;
        return source switch
        {
            DataSource.MusicBrainz when MusicBrainzFolder().IsMatch(name) => Exact(name, "yyyyMMdd-HHmmss"),
            DataSource.MusicBrainz when MusicBrainzTimestamp().Match(name) is { Success: true } m => Exact(m.Groups["at"].Value, "yyyy-MM-dd HH:mm:ss"),
            DataSource.Discogs when DiscogsDate().IsMatch(name) => Exact(name, "yyyyMMdd"),
            _ => null,
        };
    }

    /// <summary>
    /// The advice for one source. <paramref name="installedAt"/> is the installed release's date (Wikimedia: when its texts were last fetched),
    /// null when nothing was imported; <paramref name="availableAt"/> the newest published release's date, null when no check succeeded yet.
    /// </summary>
    public static UpdateAdvice Advise(DataSource source, DateTimeOffset? installedAt, DateTimeOffset? availableAt, DateTimeOffset now)
    {
        if (installedAt is not { } installed) return UpdateAdvice.NotInstalled;
        if (source == DataSource.Wikimedia) return now - installed >= WikimediaRefreshAfter ? UpdateAdvice.UpdateAvailable : UpdateAdvice.UpToDate;
        if (availableAt is not { } available) return UpdateAdvice.Unknown;
        var tolerance = source == DataSource.MusicBrainz ? MusicBrainzTolerance : TimeSpan.Zero;
        return available - installed > tolerance ? UpdateAdvice.UpdateAvailable : UpdateAdvice.UpToDate;
    }

    private static DateTimeOffset? Exact(string text, string format) =>
        DateTimeOffset.TryParseExact(text, format, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at) ? at : null;

    [GeneratedRegex(@"\A\d{8}-\d{6}\z", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex MusicBrainzFolder();

    [GeneratedRegex(@"\A(?<at>\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2})(\.\d{1,9})?\+00( \(schema \d{1,4}\))?\z", RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 1000)]
    private static partial Regex MusicBrainzTimestamp();

    [GeneratedRegex(@"\A\d{8}\z", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex DiscogsDate();
}

/// <summary>
/// Rule <c>update-check-schedule-v1</c> (slice 4.3, D-53): the worker checks for new source data once a day, plus a random part of up to
/// <see cref="MaxJitter"/> so that many installations do not all ask the sources at the same minute. The first check runs as soon as setup is
/// complete. When another chain is running the check waits <see cref="RetryWhenBusy"/> and tries again.
/// </summary>
public static class UpdateSchedule
{
    public const string Version = "update-check-schedule-v1";

    public const string Name = "update-check";

    public static readonly TimeSpan Interval = TimeSpan.FromHours(24);

    public static readonly TimeSpan MaxJitter = TimeSpan.FromHours(1);

    public static readonly TimeSpan RetryWhenBusy = TimeSpan.FromMinutes(15);

    /// <summary>The time from a check to the next one: a day plus <paramref name="jitter"/> (a fraction in [0, 1)) of <see cref="MaxJitter"/>.</summary>
    public static TimeSpan NextAfter(double jitter)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(jitter, 0d);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(jitter, 1d);
        return Interval + TimeSpan.FromSeconds(Math.Floor(MaxJitter.TotalSeconds * jitter));
    }
}

/// <summary>
/// Rule <c>large-delete-override-v1</c> (slice 4.3, review 4.1 M2): an administrator may lift rule delete-guard-v1 for an update only after the
/// last import of that source failed with <c>delete_guard</c>, and only for that source's import. The screen offers the override only then;
/// the API refuses it otherwise, so a mass delete is never one careless click away.
/// </summary>
public static class LargeDeleteOverride
{
    public const string Version = "large-delete-override-v1";

    /// <summary>Whether the request may carry the override at all: not asked for, or asked for with a chosen source whose last import was refused.</summary>
    public static bool IsValid(bool requested, IEnumerable<DataSource> chosen, IReadOnlySet<DataSource> guardFailures)
    {
        ArgumentNullException.ThrowIfNull(chosen);
        ArgumentNullException.ThrowIfNull(guardFailures);
        return !requested || chosen.Any(guardFailures.Contains);
    }

    /// <summary>Whether the import of <paramref name="source"/> in this update runs with the guard lifted.</summary>
    public static bool AppliesTo(DataSource source, bool requested, IReadOnlySet<DataSource> guardFailures)
    {
        ArgumentNullException.ThrowIfNull(guardFailures);
        return requested && guardFailures.Contains(source);
    }
}
