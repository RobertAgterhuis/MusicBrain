using Sonstellation.Domain.Catalog;

namespace Sonstellation.Domain.Exploration;

/// <summary>FR-020: which relation types each lens shows by default, and the order in which neighbours compete for the node cap (FR-013).</summary>
public static class Lenses
{
    public static IReadOnlySet<RelationType> DefaultTypes(Lens lens) => lens switch
    {
        Lens.People => new HashSet<RelationType> { RelationType.MemberOf, RelationType.SideProject, RelationType.SoloProject, RelationType.Collaboration },
        Lens.Sound => new HashSet<RelationType> { RelationType.SimilarTo, RelationType.InfluencedBy },
        Lens.Credits => new HashSet<RelationType> { RelationType.Credit, RelationType.FeaturedOn, RelationType.Collaboration },
        _ => throw new ArgumentOutOfRangeException(nameof(lens)),
    };

    /// <summary>
    /// Cap priority: a neighbour's best (lowest) priority over its relations to the centre decides its place; ties by prominence, then MBID.
    /// Members and projects first because they answer "who played with whom" (the Phase 1 demo).
    /// </summary>
    public static int CapPriority(RelationType type) => type switch
    {
        RelationType.MemberOf => 0,
        RelationType.SideProject => 1,
        RelationType.SoloProject => 2,
        RelationType.Collaboration => 3,
        RelationType.FeaturedOn => 4,
        RelationType.InfluencedBy => 5,
        RelationType.SimilarTo => 6,
        RelationType.Credit => 7,
        _ => throw new ArgumentOutOfRangeException(nameof(type)),
    };
}
