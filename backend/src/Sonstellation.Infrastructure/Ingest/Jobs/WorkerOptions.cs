using Microsoft.Extensions.Configuration;

namespace Sonstellation.Infrastructure.Ingest.Jobs;

/// <summary>
/// The worker's settings (ADR 0018), section <c>Worker</c> in the environment (<c>Worker__DataRoot</c>, …). Defaults are the official source
/// locations; a different base URL must still be on <see cref="AllowedHosts"/>.
/// </summary>
public sealed record WorkerOptions
{
    public const long Gigabyte = 1L << 30;

    /// <summary>Downloads and extracted dumps live under this folder (the compose <c>data</c> volume).</summary>
    public required string DataRoot { get; init; }

    /// <summary>Hosts a download may reach, redirects included (ADR 0018 §4). Exact names, case-insensitive.</summary>
    public IReadOnlyList<string> AllowedHosts { get; init; } = ["data.metabrainz.org", "data.discogs.com"];

    public Uri MusicBrainzBaseUri { get; init; } = new("https://data.metabrainz.org/pub/musicbrainz/data/fullexport/");

    public Uri DiscogsBaseUri { get; init; } = new("https://data.discogs.com/");

    /// <summary>Largest file a download accepts (the MusicBrainz core dump was 7.3 GiB and Discogs releases 10.6 GiB on 2026-12-06).</summary>
    public long MaxFileBytes { get; init; } = 32 * Gigabyte;

    /// <summary>Largest single file extracted from a MusicBrainz archive, and the most all extracted files of one archive may take.</summary>
    public long MaxExtractedFileBytes { get; init; } = 32 * Gigabyte;

    public long MaxExtractedBytes { get; init; } = 64 * Gigabyte;

    /// <summary>
    /// Optional: a path on the database's file system (the compose file mounts the database volume read-only here), so an import is refused
    /// when the database disk is short (rule disk-check-v1, CLAUDE.md note 27). Without it only the data volume is checked.
    /// </summary>
    public string? DatabaseDiskPath { get; init; }

    /// <summary>Wikimedia: User-Agent with a contact URL (ADR 0008); without it the Wikimedia download fails with configuration_missing.</summary>
    public string? WikimediaUserAgent { get; init; }

    /// <summary>Wikimedia: how many of the most prominent artists get their lead sections fetched.</summary>
    public int WikimediaTop { get; init; } = 10_000;

    /// <summary>Tests only: plain http to a loopback stub. Never set in a deployment.</summary>
    public bool AllowLoopbackHttp { get; init; }

    public static WorkerOptions FromConfiguration(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var section = configuration.GetSection("Worker");
        var defaults = new WorkerOptions { DataRoot = "" };
        return new WorkerOptions
        {
            DataRoot = section["DataRoot"] is { Length: > 0 } root ? root
                : throw new InvalidOperationException("Set Worker__DataRoot to the folder for downloads (ADR 0018)."),
            AllowedHosts = section.GetSection("AllowedHosts").Get<string[]>() is { Length: > 0 } hosts ? hosts : defaults.AllowedHosts,
            MaxFileBytes = section.GetValue("MaxFileBytes", defaults.MaxFileBytes),
            DatabaseDiskPath = section["DatabaseDiskPath"] is { Length: > 0 } db ? db : null,
            WikimediaUserAgent = configuration["Wikimedia:UserAgent"],
            WikimediaTop = section.GetValue("WikimediaTop", defaults.WikimediaTop),
        };
    }
}
