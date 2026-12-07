using System.Text.RegularExpressions;

namespace Sonstellation.Domain.Ops;

/// <summary>
/// Rule <c>checksum-file-v1</c> (ADR 0018 §4): reads a published SHA-256 list in the <c>sha256sum</c> layout — MusicBrainz <c>SHA256SUMS</c>
/// (<c>hash *name</c>, binary mode) and Discogs <c>discogs_YYYYMMDD_CHECKSUM.txt</c> (<c>hash name</c>); text mode (<c>hash  name</c>) is
/// read too. Only SHA-256 is accepted (MusicBrainz also publishes MD5SUMS; MD5 is not used). A name must be a plain file name. One malformed
/// or repeated line makes the whole file invalid: a list we cannot read fully is not trusted partly.
/// </summary>
public static partial class ChecksumFile
{
    public const string Version = "checksum-file-v1";

    /// <summary>Longest list accepted; the real ones are under 1 KB.</summary>
    public const int MaxLength = 64 * 1024;

    /// <summary>The file's entries (file name → lowercase hex SHA-256), or null when the text is not a valid list.</summary>
    public static IReadOnlyDictionary<string, string>? Parse(string? text)
    {
        if (string.IsNullOrEmpty(text) || text.Length > MaxLength) return null;
        var entries = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.Length == 0) continue;
            var match = Line().Match(line);
            if (!match.Success) return null;
            var name = match.Groups["name"].Value;
            if (name is "." or ".." || !entries.TryAdd(name, match.Groups["hash"].Value.ToLowerInvariant())) return null;
        }

        return entries.Count == 0 ? null : entries;
    }

    /// <summary>Whether a computed hash (any case) equals the published one.</summary>
    public static bool Matches(string published, string computed)
    {
        ArgumentNullException.ThrowIfNull(published);
        ArgumentNullException.ThrowIfNull(computed);
        return string.Equals(published, computed, StringComparison.OrdinalIgnoreCase);
    }

    [GeneratedRegex(@"\A(?<hash>[0-9A-Fa-f]{64}) [ *]?(?<name>[A-Za-z0-9._+-]{1,200})\z", RegexOptions.CultureInvariant)]
    private static partial Regex Line();
}
