using System.Security.Cryptography;
using System.Text;
using Sonstellation.Domain.Catalog;
using Sonstellation.Domain.Common;

namespace Sonstellation.Domain.Paths;

/// <summary>FR-050: a validated path request between two different artists over a non-empty set of relation types.</summary>
public sealed record PathQuery
{
    public const int DefaultMaxHops = 6;
    public const int MaxMaxHops = 6;

    public PathQuery(Mbid from, Mbid to, IReadOnlySet<RelationType> types, int maxHops = DefaultMaxHops)
    {
        if (from == to) throw new ArgumentException("Choose two different artists.", nameof(to));
        if (maxHops is < 1 or > MaxMaxHops) throw new ArgumentOutOfRangeException(nameof(maxHops));
        ArgumentNullException.ThrowIfNull(types);
        if (types.Count == 0) throw new ArgumentException("At least one relation type.", nameof(types));
        (From, To, Types, MaxHops) = (from, to, types, maxHops);
    }

    /// <summary>Every relation type: a path may use any typed, sourced relation unless the user narrows it (FR-050).</summary>
    public static IReadOnlySet<RelationType> AllTypes { get; } = Enum.GetValues<RelationType>().ToHashSet();

    public Mbid From { get; }
    public Mbid To { get; }
    public IReadOnlySet<RelationType> Types { get; }
    public int MaxHops { get; }
}

/// <summary>Deterministic id of a path result: the query and the data version it was computed on (NFR-02, domain model).</summary>
public readonly record struct PathId(string Value)
{
    public static PathId For(PathQuery query, DataVersion dataVersion)
    {
        ArgumentNullException.ThrowIfNull(query);
        var types = string.Join(',', query.Types.Select(t => t.WireName()).Order(StringComparer.Ordinal));
        var canonical = $"{PathRules.Version}|{query.From}|{query.To}|{types}|{query.MaxHops}|{dataVersion.Value}";
        return new PathId(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)).AsSpan(0, 16)));
    }

    public override string ToString() => Value;
}

public enum PathOutcome
{
    /// <summary>A shortest path within the hop limit.</summary>
    Found,

    /// <summary>The search was exhaustive: no path within the hop limit over these types.</summary>
    NoPath,

    /// <summary>The node budget ran out first (ADR 0002 §4): a path may exist; never shown as "no path exists".</summary>
    BudgetExceeded,
}
