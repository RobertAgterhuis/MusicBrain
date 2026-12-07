using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Ops;

namespace Sonstellation.Infrastructure.Ingest.Jobs;

/// <summary>A published file: its URL, its SHA-256 from the source's own checksum list, and its length from a HEAD request.</summary>
public sealed record DumpFile(string Name, Uri Uri, string Sha256, long Size);

/// <summary>
/// A download job's result (stored in <c>ops.job.result</c>): the release it chose and, once done, the path the import reads, relative to the
/// data folder. Stored after the first step, so a resumed job keeps downloading the same release even when a newer one appeared meanwhile.
/// </summary>
public sealed record DownloadResult(string Version, IReadOnlyList<DumpFile> Files, string? Path = null)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    public static DownloadResult? FromJson(string? json) => string.IsNullOrEmpty(json) ? null : JsonSerializer.Deserialize<DownloadResult>(json, Json);
}

/// <summary>
/// The official locations (ADR 0018 §4, checked 2026-12-06).
/// MusicBrainz: <c>fullexport/LATEST</c> holds the newest folder name (<c>20261205-002220</c>); the folder has <c>SHA256SUMS</c> (binary mode,
/// <c>hash *name</c>), <c>MD5SUMS</c> and detached GPG signatures (<c>.asc</c>); its listing rounds sizes ("7G"), so lengths come from HEAD.
/// Discogs: <c>data.discogs.com</c> lists a year with <c>?prefix=data%2F{year}%2F</c> and serves a file with <c>?download=data%2F{year}%2F{name}</c>
/// directly (no redirect; range requests work); each month has <c>discogs_{yyyyMMdd}_CHECKSUM.txt</c> (<c>hash name</c>, SHA-256). The listing
/// shows no sizes, so lengths come from HEAD too.
/// </summary>
public sealed partial class DumpSources(SourceDownloader downloader, WorkerOptions options, TimeProvider time)
{
    /// <summary>The MusicBrainz archives the pipeline reads: the core tables and the derived ones (tags, ratings).</summary>
    public static readonly IReadOnlyList<string> MusicBrainzArchives = ["mbdump.tar.bz2", "mbdump-derived.tar.bz2"];

    public async Task<DownloadResult> ResolveMusicBrainzAsync(CancellationToken cancellationToken)
    {
        var latest = (await downloader.GetTextAsync(new Uri(options.MusicBrainzBaseUri, "LATEST"), 64, cancellationToken).ConfigureAwait(false)).Trim();
        if (!MusicBrainzFolder().IsMatch(latest))
        {
            throw new JobFailedException(JobErrorCodes.SourceUnavailable, "MusicBrainz LATEST does not name a dump folder.");
        }

        var folder = new Uri(options.MusicBrainzBaseUri, latest + "/");
        var sums = await ChecksumsAsync(new Uri(folder, "SHA256SUMS"), cancellationToken).ConfigureAwait(false);
        var files = new List<DumpFile>();
        foreach (var name in MusicBrainzArchives) files.Add(await FileAsync(name, new Uri(folder, name), sums, cancellationToken).ConfigureAwait(false));
        return new DownloadResult(latest, files);
    }

    public async Task<DownloadResult> ResolveDiscogsAsync(CancellationToken cancellationToken)
    {
        var year = time.GetUtcNow().Year;
        foreach (var y in new[] { year, year - 1 })
        {
            var listing = await downloader.GetTextAsync(DiscogsUri("prefix", $"data/{y}/"), 1 << 20, cancellationToken).ConfigureAwait(false);
            // The newest month that lists both its releases dump and its checksum file (slice 4.3): a month still being uploaded is skipped, not
            // reported as checksum_missing.
            var checksummed = DiscogsChecksums().Matches(listing).Select(m => m.Groups["date"].Value).ToHashSet(StringComparer.Ordinal);
            var latest = DiscogsReleases().Matches(listing).Select(m => m.Groups["date"].Value)
                .Where(d => d.StartsWith(y.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal) && checksummed.Contains(d))
                .Order(StringComparer.Ordinal).LastOrDefault();
            if (latest is null) continue;
            var sums = await ChecksumsAsync(DiscogsUri("download", $"data/{y}/discogs_{latest}_CHECKSUM.txt"), cancellationToken).ConfigureAwait(false);
            var name = $"discogs_{latest}_releases.xml.gz";
            return new DownloadResult(latest, [await FileAsync(name, DiscogsUri("download", $"data/{y}/{name}"), sums, cancellationToken).ConfigureAwait(false)]);
        }

        throw new JobFailedException(JobErrorCodes.SourceUnavailable, "No Discogs releases dump found for this or last year.");
    }

    private Uri DiscogsUri(string parameter, string key) => new(options.DiscogsBaseUri, $"?{parameter}={Uri.EscapeDataString(key)}");

    private async Task<IReadOnlyDictionary<string, string>> ChecksumsAsync(Uri uri, CancellationToken cancellationToken) =>
        ChecksumFile.Parse(await downloader.GetTextAsync(uri, ChecksumFile.MaxLength, cancellationToken).ConfigureAwait(false))
        ?? throw new JobFailedException(JobErrorCodes.ChecksumMissing, $"{SourceDownloader.Describe(uri)} is not a SHA-256 checksum list.");

    private async Task<DumpFile> FileAsync(string name, Uri uri, IReadOnlyDictionary<string, string> sums, CancellationToken cancellationToken)
    {
        if (!sums.TryGetValue(name, out var sha)) throw new JobFailedException(JobErrorCodes.ChecksumMissing, $"No published checksum for {name}.");
        return new DumpFile(name, uri, sha, await downloader.GetLengthAsync(uri, cancellationToken).ConfigureAwait(false));
    }

    [GeneratedRegex(@"\A\d{8}-\d{6}\z", RegexOptions.CultureInvariant)]
    private static partial Regex MusicBrainzFolder();

    [GeneratedRegex(@"discogs_(?<date>\d{8})_releases\.xml\.gz", RegexOptions.CultureInvariant)]
    private static partial Regex DiscogsReleases();

    [GeneratedRegex(@"discogs_(?<date>\d{8})_CHECKSUM\.txt", RegexOptions.CultureInvariant)]
    private static partial Regex DiscogsChecksums();
}
