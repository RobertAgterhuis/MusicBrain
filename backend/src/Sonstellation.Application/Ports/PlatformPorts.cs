namespace Sonstellation.Application.Ports;

// Brief §7: time, randomness and ids are injected — no hidden now()/random(). Time comes from System.TimeProvider.

/// <summary>Seeded randomness (FR-060 "Surprise me": same seed → same result).</summary>
public interface IRandomSource
{
    IRandom Create(long seed);
}

public interface IRandom
{
    int NextIndex(int maxExclusive);
}

public interface IIdGenerator
{
    Guid NewId();
}

/// <summary>Cryptographically secure random bytes for secrets such as share-link tokens (D-41); never seeded, never logged.</summary>
public interface ISecretGenerator
{
    byte[] NewBytes(int count);
}

/// <summary>ADR 0004: the authenticated caller, from a validated OIDC token. Anonymous for public endpoints.</summary>
public interface ICurrentUser
{
    bool IsAuthenticated { get; }

    string? Subject { get; }

    /// <summary>The token's issuer (<c>iss</c>); with <see cref="Subject"/> it identifies the person (FR-090).</summary>
    string? Issuer { get; }

    /// <summary>The user name from the token (`preferred_username`); only stored for admins, as the "who" of the audit (FR-110).</summary>
    string? Name { get; }

    /// <summary>
    /// Whether the token carries the provider's administrator role — the break-glass account (ADR 0021). It counts as Administrator whatever
    /// the user list says (rule access-v1); nothing else is decided by a role in a token. What a caller may do is asked from
    /// <c>ICallerAccess</c>, never from this.
    /// </summary>
    bool HasBreakGlassRole => false;

    /// <summary>
    /// The e-mail address claim the installation is configured to read (<c>Access__AddressClaim</c>), as issued. Used once, to bind an
    /// invitation at the first sign-in where the provider kind binds by address (rule invitation-binding-v1); never stored from here and never
    /// used to decide access afterwards.
    /// </summary>
    string? Address => null;

    /// <summary>The value of the claim that proves the provider verified <see cref="Address"/> (<c>Access__AddressVerifiedClaim</c>), as issued.</summary>
    string? AddressProof => null;
}
