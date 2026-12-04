using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Sonstellation.Infrastructure.Ingest.Wikimedia;

/// <summary>Wikidata P737 "influenced by": <paramref name="SubjectQid"/> was influenced by <paramref name="ObjectQid"/>.</summary>
public sealed record WikidataInfluence(string SubjectQid, string ObjectQid, bool Referenced);

/// <summary>A Wikipedia page summary (the lead section as plain text) with the revision it was taken from (ADR 0008: CC BY-SA 4.0).</summary>
public sealed record WikipediaSummary(
    [property: JsonPropertyName("qid")] string Qid,
    [property: JsonPropertyName("lang")] string Language,
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("revision")] string RevisionId,
    [property: JsonPropertyName("extract")] string Extract,
    [property: JsonPropertyName("url")] string Url,
    [property: JsonPropertyName("retrieved_at")] DateTimeOffset RetrievedAt);

/// <summary>
/// ADR 0014: a Wikimedia snapshot is the versioned input of the Wikimedia pipeline, like a dump is for MusicBrainz. Fetching (network) writes
/// it; importing reads only it, so an import is reproducible. Files: influences.tsv, summaries.jsonl, MANIFEST.json. Rows are sorted and
/// written with LF line endings, so the same content gives the same bytes; the version is a hash over the files.
/// </summary>
public sealed class WikimediaSnapshot
{
    public const string FormatVersion = "wm-snapshot-v1";

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = false, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static readonly JsonSerializerOptions ManifestJson = new() { WriteIndented = true };

    private WikimediaSnapshot(string version, IReadOnlyList<WikidataInfluence> influences, IReadOnlyList<WikipediaSummary> summaries)
    {
        Version = version;
        Influences = influences;
        Summaries = summaries;
    }

    /// <summary>"wm-" + 16 hex chars of SHA-256 over the format version and the files' bytes.</summary>
    public string Version { get; }

    public IReadOnlyList<WikidataInfluence> Influences { get; }

    public IReadOnlyList<WikipediaSummary> Summaries { get; }

    public static async Task<string> WriteAsync(string directory, IEnumerable<WikidataInfluence> influences, IEnumerable<WikipediaSummary> summaries,
        CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(directory);
        var influenceText = InfluencesText(influences);
        var summaryText = SummariesText(summaries);
        await File.WriteAllTextAsync(Path.Combine(directory, "influences.tsv"), influenceText, cancellationToken).ConfigureAwait(false);
        await File.WriteAllTextAsync(Path.Combine(directory, "summaries.jsonl"), summaryText, cancellationToken).ConfigureAwait(false);
        var version = VersionOf(influenceText, summaryText);
        var manifest = JsonSerializer.Serialize(new { format = FormatVersion, version }, ManifestJson);
        await File.WriteAllTextAsync(Path.Combine(directory, "MANIFEST.json"), manifest.ReplaceLineEndings("\n") + "\n", cancellationToken).ConfigureAwait(false);
        return version;
    }

    public static async Task<WikimediaSnapshot> ReadAsync(string directory, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        var influenceText = await File.ReadAllTextAsync(Path.Combine(directory, "influences.tsv"), cancellationToken).ConfigureAwait(false);
        var summaryText = await File.ReadAllTextAsync(Path.Combine(directory, "summaries.jsonl"), cancellationToken).ConfigureAwait(false);

        var influences = new List<WikidataInfluence>();
        foreach (var line in influenceText.Split('\n', StringSplitOptions.RemoveEmptyEntries).Skip(1))
        {
            var c = line.Split('\t');
            if (c.Length != 3 || !IsQid(c[0]) || !IsQid(c[1]) || c[2] is not ("0" or "1"))
            {
                throw new InvalidDataException($"influences.tsv: malformed row '{line}'.");
            }

            influences.Add(new WikidataInfluence(c[0], c[1], c[2] == "1"));
        }

        var summaries = new List<WikipediaSummary>();
        foreach (var line in summaryText.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var s = JsonSerializer.Deserialize<WikipediaSummary>(line, Json) ?? throw new InvalidDataException("summaries.jsonl: empty row.");
            if (!IsQid(s.Qid) || s.Language is not ("en" or "nl") || string.IsNullOrWhiteSpace(s.RevisionId) || string.IsNullOrWhiteSpace(s.Extract))
            {
                throw new InvalidDataException($"summaries.jsonl: malformed row for {s.Qid}/{s.Language}.");
            }

            summaries.Add(s);
        }

        return new WikimediaSnapshot(VersionOf(influenceText, summaryText), influences, summaries);
    }

    public static bool IsQid(string text) =>
        text.Length is > 1 and <= 20 && text[0] == 'Q' && text.AsSpan(1).IndexOfAnyExceptInRange('0', '9') < 0;

    internal static string InfluencesText(IEnumerable<WikidataInfluence> rows)
    {
        var sb = new StringBuilder("subject_qid\tobject_qid\treferenced\n");
        foreach (var r in rows.Distinct().OrderBy(r => QidNumber(r.SubjectQid)).ThenBy(r => QidNumber(r.ObjectQid)).ThenBy(r => r.Referenced))
        {
            sb.Append(r.SubjectQid).Append('\t').Append(r.ObjectQid).Append('\t').Append(r.Referenced ? '1' : '0').Append('\n');
        }

        return sb.ToString();
    }

    internal static string SummariesText(IEnumerable<WikipediaSummary> rows)
    {
        var sb = new StringBuilder();
        foreach (var r in rows.OrderBy(r => QidNumber(r.Qid)).ThenBy(r => r.Language, StringComparer.Ordinal))
        {
            sb.Append(JsonSerializer.Serialize(r, Json)).Append('\n');
        }

        return sb.ToString();
    }

    private static string VersionOf(string influences, string summaries)
    {
        var bytes = Encoding.UTF8.GetBytes($"{FormatVersion}\n{influences}\n{summaries}");
        return "wm-" + Convert.ToHexStringLower(SHA256.HashData(bytes))[..16];
    }

    private static long QidNumber(string qid) => long.Parse(qid.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture);
}
