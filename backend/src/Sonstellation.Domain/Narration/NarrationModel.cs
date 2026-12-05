using System.Text.RegularExpressions;
using Sonstellation.Domain.Catalog;

namespace Sonstellation.Domain.Narration;

/// <summary>AI-02: one narrated statement and the evidence it rests on (contracts/narration-schema.json, segment).</summary>
public sealed record NarrationSegment(
    int? HopIndex,
    string Text,
    IReadOnlyList<RelationId> EvidenceRelationIds,
    IReadOnlyList<string>? EvidenceSnippetIds = null)
{
    public IReadOnlyList<string> SnippetIds => EvidenceSnippetIds ?? [];
}

/// <summary>What a segment may cite: the relations and snippets of the grounding bundle, and the number of hops of the narrated path.</summary>
public sealed record GroundingScope(IReadOnlySet<RelationId> RelationIds, IReadOnlySet<string> SnippetIds, int HopCount);

/// <summary>
/// AI-02 / AI-07 (ADR 0007 §4): the deterministic evidence check, named <c>SegmentIsGrounded</c> in the ADR. A segment is shown only when
/// it keeps the contract of contracts/narration-schema.json (plain text of 1–600 characters without URLs or markup, 1–8 distinct cited
/// relations, at most 4 distinct snippets, a hop index inside the path) and cites nothing outside the grounding bundle.
/// Critical tier: every condition flips the result on its own (MC/DC tests) and the file is mutation-tested.
/// </summary>
public static partial class EvidenceCheck
{
    public const int MaxTextLength = 600;
    public const int MaxRelations = 8;
    public const int MaxSnippets = 4;

    public static bool IsGrounded(NarrationSegment segment, GroundingScope scope)
    {
        ArgumentNullException.ThrowIfNull(segment);
        ArgumentNullException.ThrowIfNull(scope);
        return HasPlainText(segment)
            && CitesRelations(segment)
            && segment.EvidenceRelationIds.All(scope.RelationIds.Contains)
            && CitesFewSnippets(segment)
            && segment.SnippetIds.All(scope.SnippetIds.Contains)
            && HopInsidePath(segment, scope.HopCount);
    }

    private static bool HasPlainText(NarrationSegment s) =>
        !string.IsNullOrWhiteSpace(s.Text) && s.Text.Length <= MaxTextLength && !Markup().IsMatch(s.Text);

    private static bool CitesRelations(NarrationSegment s) =>
        s.EvidenceRelationIds.Count is > 0 and <= MaxRelations && s.EvidenceRelationIds.Distinct().Count() == s.EvidenceRelationIds.Count;

    private static bool CitesFewSnippets(NarrationSegment s) =>
        s.SnippetIds.Count <= MaxSnippets && s.SnippetIds.Distinct(StringComparer.Ordinal).Count() == s.SnippetIds.Count;

    private static bool HopInsidePath(NarrationSegment s, int hopCount) => s.HopIndex is null || (s.HopIndex >= 0 && s.HopIndex < hopCount);

    // Rendered as text, never as markup (schema: no Markdown, no HTML, no URLs): a URL scheme, a tag, a Markdown link or a bare domain with a
    // common top-level domain is refused (security review: "visit evil.com" from an injected artist name would otherwise be cached). So is a
    // UUID: relation ids belong in evidenceRelationIds, never in the text a reader sees (found by the evals of slice 2.4).
    [GeneratedRegex(@"://|<\s*[A-Za-z/!]|\]\(|www\.|\b[A-Za-z0-9-]+\.(com|net|org|io|info|biz|xyz|app|dev|ru|cn|ly|gg|me|co|tk)\b|\b[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex Markup();
}
