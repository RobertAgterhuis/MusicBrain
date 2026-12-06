using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Xml;
using System.Xml.Linq;
using Sonstellation.Domain.Catalog;

namespace Sonstellation.Infrastructure.Ingest.Discogs;

/// <summary>One musical credit on a Discogs release: <see cref="Credited"/> worked on a release by <see cref="Main"/> (Discogs artist ids).</summary>
public readonly record struct DiscogsCredit(long ReleaseId, long? MasterId, short? Year, long Credited, long Main, CreditCategory Category);

/// <summary>
/// D-27: streams a Discogs monthly releases dump (<c>discogs_YYYYMMDD_releases.xml.gz</c>, CC0) one release at a time and yields its musical
/// credits (rule <see cref="DiscogsCreditRole"/>). Release-level credits go to the release's artists; track-level credits go to the track's
/// artists, or the release's when the track names none. "Various" (Discogs id 194) is never a credited artist or a main artist. Credits
/// whose artists the caller cannot resolve are dropped early by the <c>keep</c> predicate, so the dump never has to fit in memory.
/// </summary>
public static class DiscogsReleaseReader
{
    /// <summary>Discogs's "Various" artist: a compilation placeholder, not an artist.</summary>
    public const long Various = 194;

    public static async IAsyncEnumerable<DiscogsCredit> ReadAsync(
        Stream dump, Func<long, bool> keep, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(dump);
        ArgumentNullException.ThrowIfNull(keep);
        var settings = new XmlReaderSettings { Async = true, DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, IgnoreWhitespace = true };
        using var reader = XmlReader.Create(dump, settings);
        await reader.MoveToContentAsync().ConfigureAwait(false);
        while (!reader.EOF)
        {
            // ReadFrom consumes the whole <release> and leaves the reader on the next node, so it is not read again here.
            if (reader.NodeType == XmlNodeType.Element && reader.Name == "release")
            {
                var release = (XElement)await XNode.ReadFromAsync(reader, cancellationToken).ConfigureAwait(false);
                foreach (var credit in CreditsOf(release, keep)) yield return credit;
            }
            else
            {
                await reader.ReadAsync().ConfigureAwait(false);
            }
        }
    }

    /// <summary>Opens a <c>.xml.gz</c> dump (or a plain <c>.xml</c> file, for fixtures).</summary>
    public static Stream Open(string path)
    {
        var file = File.OpenRead(path);
        return path.EndsWith(".gz", StringComparison.OrdinalIgnoreCase) ? new GZipStream(file, CompressionMode.Decompress) : file;
    }

    internal static IEnumerable<DiscogsCredit> CreditsOf(XElement release, Func<long, bool> keep)
    {
        if (!long.TryParse((string?)release.Attribute("id"), out var releaseId)) yield break;
        long? master = long.TryParse((string?)release.Element("master_id"), out var m) ? m : null;
        var year = YearOf((string?)release.Element("released"));
        var mains = ArtistIds(release.Element("artists")).Where(keep).ToList();

        foreach (var credit in Credits(release.Element("extraartists"), mains, releaseId, master, year, keep)) yield return credit;
        foreach (var track in release.Element("tracklist")?.Elements("track") ?? [])
        {
            var trackArtists = ArtistIds(track.Element("artists")).ToList();
            var trackMains = trackArtists.Count > 0 ? trackArtists.Where(keep).ToList() : mains;
            foreach (var credit in Credits(track.Element("extraartists"), trackMains, releaseId, master, year, keep)) yield return credit;
        }
    }

    private static IEnumerable<DiscogsCredit> Credits(
        XElement? extraArtists, List<long> mains, long releaseId, long? master, short? year, Func<long, bool> keep)
    {
        if (extraArtists is null || mains.Count == 0) yield break;
        foreach (var artist in extraArtists.Elements("artist"))
        {
            if (!long.TryParse((string?)artist.Element("id"), out var credited) || credited is 0 or Various || !keep(credited)) continue;
            foreach (var category in DiscogsCreditRole.Classify((string?)artist.Element("role")))
            {
                foreach (var main in mains)
                {
                    if (main != credited) yield return new DiscogsCredit(releaseId, master, year, credited, main, category);
                }
            }
        }
    }

    private static IEnumerable<long> ArtistIds(XElement? artists) =>
        (artists?.Elements("artist") ?? [])
            .Select(a => long.TryParse((string?)a.Element("id"), out var id) ? id : 0)
            .Where(id => id is not 0 and not Various)
            .Distinct();

    /// <summary>"1999-03-00", "1999" or empty → the year when it is a plausible four-digit year.</summary>
    internal static short? YearOf(string? released) =>
        released is { Length: >= 4 } && short.TryParse(released.AsSpan(0, 4), out var y) && y is >= 1000 and <= 2100 ? y : null;
}
