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

    bool IsAdministrator { get; }
}
