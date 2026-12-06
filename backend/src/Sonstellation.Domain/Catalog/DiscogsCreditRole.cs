using System.Text.RegularExpressions;

namespace Sonstellation.Domain.Catalog;

/// <summary>What a Discogs credit says about the musical tie between the credited artist and the release's artist (D-27).</summary>
public enum CreditCategory
{
    Performer,
    Writer,
    Producer,
    Engineer,
}

/// <summary>
/// D-27, rule <see cref="RuleVersion"/>: which Discogs release credits become artist-level <c>credit</c> relations. A Discogs role field holds
/// one or more roles separated by commas, each with optional details in square brackets ("Guitar [Lead], Vocals"). Each role is classified
/// on its own; non-musical roles (artwork, photography, mastering and cutting, management, companies, crew) give nothing, so a sleeve
/// designer is not a musical neighbour. Any other role is a performance (Discogs's instrument and vocal list is long and open-ended).
/// </summary>
public static partial class DiscogsCreditRole
{
    public const string RuleVersion = "discogs-credit-role-v1";

    /// <summary>The distinct categories of a role field, in enum order; empty when no role in it is musical.</summary>
    public static IReadOnlyList<CreditCategory> Classify(string? roleField)
    {
        if (string.IsNullOrWhiteSpace(roleField)) return [];
        var categories = new SortedSet<CreditCategory>();
        foreach (var raw in Brackets().Replace(roleField, " ").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (ClassifyOne(raw.ToLowerInvariant()) is { } category) categories.Add(category);
        }

        return [.. categories];
    }

    private static CreditCategory? ClassifyOne(string role)
    {
        if (role.Length == 0 || NonMusical().IsMatch(role)) return null;
        if (Producer().IsMatch(role)) return CreditCategory.Producer;
        if (Engineer().IsMatch(role)) return CreditCategory.Engineer;
        if (Writer().IsMatch(role)) return CreditCategory.Writer;
        return CreditCategory.Performer;
    }

    [GeneratedRegex(@"\[[^\]]*\]", RegexOptions.CultureInvariant)]
    private static partial Regex Brackets();

    // Visual, liner notes, mastering / cutting / pressing, management and business, companies, crew, film and video, and "other".
    [GeneratedRegex(@"\b(art|artwork|design|designer|layout|photo\w*|illustrat\w*|graphics|typography|painting|cover|sleeve|liner|notes|booklet|lacquer|master\w*|cut by|dmm|pressed|manufactur\w*|management|manager|a&r|copyright|published|publisher|licen[cs]ed|distributed|marketed|promotion|booking|legal|lawyer|coordinator|coordination|executive|crew|tour|technician|tech|roadie|video|film|director|directed|translated|edited|compiled|stylist|make-up|hair|catering|other|label|copyist|transcription|authoring|research|sponsor|thanks|dedicated|liner)\b",
        RegexOptions.CultureInvariant)]
    private static partial Regex NonMusical();

    [GeneratedRegex(@"\b(producer|co-producer|produced|production|remix|remixed|re-mix)\b", RegexOptions.CultureInvariant)]
    private static partial Regex Producer();

    [GeneratedRegex(@"\b(engineer|recorded|recording|mixed|mix|mixing)\b", RegexOptions.CultureInvariant)]
    private static partial Regex Engineer();

    [GeneratedRegex(@"\b(written-by|written|writer|songwriter|composed|composer|music by|lyrics|words|arranged|arranger|orchestrated|orchestration)\b",
        RegexOptions.CultureInvariant)]
    private static partial Regex Writer();
}
