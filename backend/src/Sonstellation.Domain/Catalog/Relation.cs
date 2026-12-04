using System.Security.Cryptography;
using System.Text;
using Sonstellation.Domain.Common;

namespace Sonstellation.Domain.Catalog;

public enum RelationType
{
    MemberOf,
    SideProject,
    SoloProject,
    Collaboration,
    FeaturedOn,
    Credit,
    SimilarTo,
    InfluencedBy,
}

public static class RelationTypes
{
    /// <summary>FR-011: <c>similar_to</c> is an opinion, never drawn as a hard line.</summary>
    public static bool IsOpinion(this RelationType type) => type == RelationType.SimilarTo;

    /// <summary>Wire names used by the API and the query schema (D-14: American English, snake_case values).</summary>
    public static string WireName(this RelationType type) => type switch
    {
        RelationType.MemberOf => "member_of",
        RelationType.SideProject => "side_project",
        RelationType.SoloProject => "solo_project",
        RelationType.Collaboration => "collaboration",
        RelationType.FeaturedOn => "featured_on",
        RelationType.Credit => "credit",
        RelationType.SimilarTo => "similar_to",
        RelationType.InfluencedBy => "influenced_by",
        _ => throw new ArgumentOutOfRangeException(nameof(type)),
    };
}

/// <summary>Deterministic relation identifier: the same source record always yields the same id (R-03, NFR-02).</summary>
public readonly record struct RelationId(Guid Value)
{
    // Fixed namespace for Sonstellation relation ids (RFC 9562 name-based UUID, version 5). Never change it: ids would change.
    private static readonly Guid Namespace = new("6f1c5b0e-2d1a-5c8e-9b7a-3e4f5a6b7c8d");

    public static RelationId For(SourceId source, string sourceRecordId, RelationType type)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceRecordId);
        return new RelationId(NameBasedUuidV5(Namespace, $"{source}|{sourceRecordId}|{type.WireName()}"));
    }

    private static Guid NameBasedUuidV5(Guid ns, string name)
    {
        Span<byte> nsBytes = stackalloc byte[16];
        ns.TryWriteBytes(nsBytes, bigEndian: true, out _);
        var nameBytes = Encoding.UTF8.GetBytes(name);
        var input = new byte[16 + nameBytes.Length];
        nsBytes.CopyTo(input);
        nameBytes.CopyTo(input, 16);
#pragma warning disable CA5350 // SHA-1 is mandated by RFC 9562 for version-5 UUIDs; not used for security.
        var hash = SHA1.HashData(input);
#pragma warning restore CA5350
        hash[6] = (byte)((hash[6] & 0x0F) | 0x50); // version 5
        hash[8] = (byte)((hash[8] & 0x3F) | 0x80); // RFC 4122 variant
        return new Guid(hash.AsSpan(0, 16), bigEndian: true);
    }

    public override string ToString() => Value.ToString("D");
}

/// <summary>For derived relations (side/solo project): the relations they rest on and the versioned rule that derived them.</summary>
public sealed record Evidence(IReadOnlyList<RelationId> BasedOn, string RuleId, string RuleVersion);

public readonly record struct ImportRunId(Guid Value);

/// <summary>R-02: every relation carries type, source, source record id, licence, confidence, validity and import run.</summary>
public sealed record Relation(
    RelationId Id,
    RelationType Type,
    string? Role,
    EntityRef From,
    EntityRef To,
    Period Period,
    SourceId Source,
    string SourceRecordId,
    LicenseId License,
    Confidence Confidence,
    ImportRunId ImportRun,
    Evidence? Evidence)
{
    public bool IsDerived => Source == SourceId.Derived;
}
