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

/// <summary>ADR 0004: the authenticated caller, from a validated OIDC token. Anonymous for public endpoints.</summary>
public interface ICurrentUser
{
    bool IsAuthenticated { get; }

    string? Subject { get; }

    bool IsAdministrator { get; }
}

/// <summary>ADR 0009: admin-entered external-service secrets, encrypted and write-only (FR-110).</summary>
public interface ICredentialStore
{
    Task SetAsync(string service, string secret, CancellationToken cancellationToken);

    /// <summary>Only a hint (last 4 characters of long secrets) ever leaves the store; never the value.</summary>
    Task<string?> GetHintAsync(string service, CancellationToken cancellationToken);
}
