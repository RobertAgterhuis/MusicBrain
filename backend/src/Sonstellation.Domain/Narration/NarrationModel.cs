using Sonstellation.Domain.Catalog;

namespace Sonstellation.Domain.Narration;

/// <summary>AI-02: one narrated statement and the relations it rests on (contracts/narration-schema.json).</summary>
public sealed record NarrationSegment(int? HopIndex, string Text, IReadOnlyList<RelationId> EvidenceRelationIds);

/// <summary>
/// AI-02 / AI-07: the deterministic evidence check. A segment is shown only when it cites at least one relation and every cited relation is
/// in the grounding bundle. Critical tier: MC/DC tests and mutation testing.
/// </summary>
public static class EvidenceCheck
{
    public static bool IsSupported(NarrationSegment segment, IReadOnlySet<RelationId> bundle)
    {
        ArgumentNullException.ThrowIfNull(segment);
        ArgumentNullException.ThrowIfNull(bundle);
        return HasText(segment) && CitesEvidence(segment) && AllCitedInBundle(segment, bundle);
    }

    private static bool HasText(NarrationSegment s) => !string.IsNullOrWhiteSpace(s.Text);

    private static bool CitesEvidence(NarrationSegment s) => s.EvidenceRelationIds.Count > 0;

    private static bool AllCitedInBundle(NarrationSegment s, IReadOnlySet<RelationId> bundle) => s.EvidenceRelationIds.All(bundle.Contains);
}
