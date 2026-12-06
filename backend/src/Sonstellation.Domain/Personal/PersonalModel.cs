using Sonstellation.Domain.Common;

namespace Sonstellation.Domain.Personal;

// Phase 3 contract types (FR-090…FR-096, FR-111). Owner scoping is enforced in the application layer and by PostgreSQL row-level security.

public readonly record struct UserId(Guid Value);

public sealed record AiConsent(DateTimeOffset GrantedAt, DateTimeOffset? RevokedAt)
{
    public bool IsActiveAt(DateTimeOffset moment) => GrantedAt <= moment && (RevokedAt is not { } revoked || revoked > moment);
}

/// <summary>
/// FR-090 / NFR-06: a signed-in person is known by the OIDC issuer and subject only. No display name or e-mail is stored: with e-mail as the
/// Keycloak user name, the token's user name <em>is</em> the e-mail address. The web tier shows what the session's ID token carries.
/// </summary>
public sealed record User(UserId Id, OidcIdentity Identity, DateTimeOffset CreatedAt, AiConsent? AiConsent = null);

/// <summary>The OIDC identity of a caller: issuer (<c>iss</c>) and subject (<c>sub</c>) of a validated token.</summary>
public sealed record OidcIdentity
{
    public const int MaxLength = 255;

    private OidcIdentity(string issuer, string subject) => (Issuer, Subject) = (issuer, subject);

    public string Issuer { get; }

    public string Subject { get; }

    /// <summary>Both parts present and at most <see cref="MaxLength"/> characters; otherwise no identity (the caller is treated as anonymous).</summary>
    public static OidcIdentity? From(string? issuer, string? subject) =>
        string.IsNullOrWhiteSpace(issuer) || string.IsNullOrWhiteSpace(subject) || issuer.Length > MaxLength || subject.Length > MaxLength
            ? null
            : new OidcIdentity(issuer, subject);
}

/// <summary>
/// Rule <c>owner-access-v1</c> (NFR-05, brief §6.1): a personal record is reachable only by its owner. The first statement of every personal use
/// case; PostgreSQL row-level security enforces the same rule a second time. Critical tier (MC/DC).
/// </summary>
public static class OwnerAccess
{
    public const string Version = "owner-access-v1";

    public static bool Allows(bool signedIn, UserId? caller, UserId owner) => signedIn && caller is { } c && c == owner;
}

public sealed record TrailStep(int Ordinal, EntityRef Entity, string Lens, int? Year, DateTimeOffset At);

public sealed record Trail(Guid Id, UserId Owner, DateTimeOffset StartedAt, IReadOnlyList<TrailStep> Steps);

public enum MapVisibility { Private, SharedLink }

public sealed record MapNode(EntityRef Entity, double? X, double? Y);

public sealed record Map(Guid Id, UserId Owner, string Name, string? Description, IReadOnlyList<MapNode> Nodes, MapVisibility Visibility);

public sealed record Note(Guid Id, UserId Owner, EntityRef Target, string Markdown, int Version, DateTimeOffset UpdatedAt);

/// <summary>FR-093: a user-made link. A separate type from <c>Relation</c>, so it cannot be merged into the source graph by construction.</summary>
public sealed record PersonalLink(Guid Id, UserId Owner, EntityRef From, EntityRef To, string Label, Guid? MapId);

public sealed record Tag(Guid Id, UserId Owner, string Name);
