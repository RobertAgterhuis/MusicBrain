namespace Sonstellation.Domain.Catalog;

/// <summary>FR-031: one member of a group with every membership period, in order.</summary>
public sealed record LineupMember(Artist Member, IReadOnlyList<Relation> Memberships);

/// <summary>
/// FR-031, rule <see cref="RuleVersion"/>: the order of a line-up is part of the contract (the same data gives the same chart). Members by
/// their earliest known start (unknown last), then by name (ordinal, case-insensitive), then by MBID; each member's periods by start
/// (unknown last), then end (still going last, unknown end after known ends), then relation id.
/// </summary>
public static class LineupOrder
{
    public const string RuleVersion = "lineup-order-v1";

    /// <summary>Groups member_of relations into members. Relations whose member is not in <paramref name="members"/> are left out.</summary>
    public static IReadOnlyList<LineupMember> Order(IEnumerable<Relation> memberships, IReadOnlyDictionary<Guid, Artist> members)
    {
        ArgumentNullException.ThrowIfNull(memberships);
        ArgumentNullException.ThrowIfNull(members);
        return [.. memberships
            .Where(r => r.Type == RelationType.MemberOf && members.ContainsKey(r.From.Id))
            .GroupBy(r => r.From.Id)
            .Select(g => new LineupMember(members[g.Key], [.. g.OrderBy(StartKey).ThenBy(EndKey).ThenBy(r => r.Id.Value)]))
            .OrderBy(m => m.Memberships.Min(StartKey))
            .ThenBy(m => m.Member.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(m => m.Member.Id.Value)];
    }

    private static int StartKey(Relation r) => r.Period.Begin?.Year ?? int.MaxValue;

    // Known ends first (by year), then "ended, date unknown", then "still going".
    private static int EndKey(Relation r) => r.Period.End?.Year ?? (r.Period.Ended ? int.MaxValue - 1 : int.MaxValue);
}
