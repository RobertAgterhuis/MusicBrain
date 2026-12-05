using Sonstellation.Domain.Common;

namespace Sonstellation.Domain.Personal;

// Phase 3 contract types (FR-090…FR-096, FR-111). Owner scoping is enforced in the application layer and by PostgreSQL row-level security.

public readonly record struct UserId(Guid Value);

public sealed record AiConsent(DateTimeOffset GrantedAt, DateTimeOffset? RevokedAt)
{
    public bool IsActiveAt(DateTimeOffset moment) => GrantedAt <= moment && (RevokedAt is not { } revoked || revoked > moment);
}

public sealed record User(UserId Id, string Issuer, string Subject, string DisplayName, string Locale, AiConsent? AiConsent);

public sealed record TrailStep(int Ordinal, EntityRef Entity, string Lens, int? Year, DateTimeOffset At);

public sealed record Trail(Guid Id, UserId Owner, DateTimeOffset StartedAt, IReadOnlyList<TrailStep> Steps);

public enum MapVisibility { Private, SharedLink }

public sealed record MapNode(EntityRef Entity, double? X, double? Y);

public sealed record Map(Guid Id, UserId Owner, string Name, string? Description, IReadOnlyList<MapNode> Nodes, MapVisibility Visibility);

public sealed record Note(Guid Id, UserId Owner, EntityRef Target, string Markdown, int Version, DateTimeOffset UpdatedAt);

/// <summary>FR-093: a user-made link. A separate type from <c>Relation</c>, so it cannot be merged into the source graph by construction.</summary>
public sealed record PersonalLink(Guid Id, UserId Owner, EntityRef From, EntityRef To, string Label, Guid? MapId);

public sealed record Tag(Guid Id, UserId Owner, string Name);
