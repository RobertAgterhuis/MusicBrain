using System.Text.RegularExpressions;

namespace Sonstellation.Domain.Personal;

/// <summary>
/// FR-093, rule <c>personal-link-v1</c>: a user's own connection between two artists with their own label ("reminds me of"). A personal link
/// is its own type and table — never a <see cref="Catalog.Relation"/> — so it cannot be merged into the source graph by construction. It is
/// undirected: the pair is stored in a canonical order, so A–B and B–A are the same link.
/// </summary>
public static class PersonalLinkRules
{
    public const string Version = "personal-link-v1";
    public const int MaxLabel = 60;
    public const int MaxPerUser = 1_000;

    public static IReadOnlyList<(string Field, string Message)> Validate(Guid from, Guid to, string? label)
    {
        var errors = new List<(string, string)>();
        if (from == Guid.Empty || to == Guid.Empty) errors.Add(("to", "Unknown artist."));
        else if (from == to) errors.Add(("to", "A link needs two different artists."));
        errors.AddRange(ValidateLabel(label));
        return errors;
    }

    public static IReadOnlyList<(string Field, string Message)> ValidateLabel(string? label)
    {
        var text = label?.Trim() ?? "";
        if (text.Length == 0) return [("label", "A link needs a label.")];
        if (text.Length > MaxLabel) return [("label", $"At most {MaxLabel} characters.")];
        return PersonalText.HasUnsafeCharacters(text, multiline: false) ? [("label", PersonalText.UnsafeMessage)] : [];
    }

    /// <summary>The stored order of a pair: by the ids' canonical text (lower-case, hyphenated: the default format), the same in every runtime and database.</summary>
    public static (Guid Low, Guid High) Canonical(Guid a, Guid b) =>
        // Stryker disable once Equality : for equal ids both orders are the same pair, so "<" and "<=" cannot differ.
        string.CompareOrdinal(a.ToString(), b.ToString()) <= 0 ? (a, b) : (b, a);
}

/// <summary>
/// FR-094, rule <c>tag-v1</c>: a user's own tags on artists, and favourites. A tag name is trimmed, inner white space collapsed, 1–40
/// letters, digits, spaces, hyphens, underscores or slashes (so it survives as an Obsidian tag); names are compared case-insensitively
/// (the key) and shown as first written. A tag without artists is removed.
/// </summary>
public static partial class TagRules
{
    public const string Version = "tag-v1";
    public const int MaxName = 40;
    public const int MaxPerArtist = 20;
    public const int MaxPerUser = 200;
    public const int MaxFavourites = 1_000;

    /// <summary>Artists carrying at least one of the user's tags (security review of slice 3.4: bounds storage and exports).</summary>
    public const int MaxTaggedArtists = 5_000;

    /// <summary>The tag as stored, or null when it is not a valid tag name.</summary>
    public static string? Clean(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        var text = Spaces().Replace(name.Trim(), " ");
        return text.Length <= MaxName && Allowed().IsMatch(text) ? text : null;
    }

    public static string Key(string cleanName)
    {
        ArgumentNullException.ThrowIfNull(cleanName);
        return cleanName.ToLowerInvariant();
    }

    /// <summary>A set of tags for one artist: every name valid, at most <see cref="MaxPerArtist"/> after removing duplicates (by key, first spelling kept).</summary>
    public static (IReadOnlyList<string> Tags, IReadOnlyList<(string Field, string Message)> Errors) ValidateSet(IReadOnlyList<string?> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        var cleaned = names.Select(Clean).ToList();
        if (cleaned.Any(c => c is null)) return ([], [("tags", $"A tag has 1–{MaxName} letters, digits, spaces, hyphens, underscores or slashes.")]);
        var distinct = cleaned.DistinctBy(c => Key(c!)).Select(c => c!).ToList();
        return distinct.Count > MaxPerArtist ? ([], [("tags", $"At most {MaxPerArtist} tags on an artist.")]) : (distinct, []);
    }

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex Spaces();

    [GeneratedRegex(@"^[\p{L}\p{M}\p{N} _/-]+$", RegexOptions.CultureInvariant)]
    private static partial Regex Allowed();
}
