using Sonstellation.Domain.Admin;
using Sonstellation.Domain.Common;

namespace Sonstellation.Application.Ports;

/// <summary>FR-110: the stored admin settings and their audit trail (schema <c>admin</c>).</summary>
public interface IAdminStore
{
    /// <summary>Null until an admin saves for the first time (the defaults apply then).</summary>
    Task<StoredSettings?> GetSettingsAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Saves when the stored version still equals <paramref name="expectedVersion"/> (0 = nothing stored yet) and writes the audit rows in the same
    /// transaction. Returns the new version, or null on a version conflict (nothing written).
    /// </summary>
    Task<int?> SaveSettingsAsync(
        AdminSettings settings, int expectedVersion, Actor actor, DateTimeOffset at, IReadOnlyList<AuditEntry> audit, CancellationToken cancellationToken);

    /// <summary>Newest first.</summary>
    Task<IReadOnlyList<AuditEntry>> GetAuditAsync(int limit, CancellationToken cancellationToken);
}

public sealed record StoredSettings(AdminSettings Settings, int Version, Actor? UpdatedBy, DateTimeOffset? UpdatedAt);

/// <summary>ADR 0009 §3: admin-entered external-service secrets, encrypted at rest and write-only (FR-110).</summary>
public interface ICredentialStore
{
    /// <summary>For the adapter that calls the service. Never passes through an endpoint, a log or a trace.</summary>
    Task<Secret?> GetAsync(CredentialKind kind, CancellationToken cancellationToken);

    /// <summary>Every kind, set or not, with only the hint and who/when (never the value).</summary>
    Task<IReadOnlyList<CredentialStatus>> GetStatusAsync(CancellationToken cancellationToken);

    /// <summary>Encrypts and stores the value; the audit row is written in the same transaction.</summary>
    Task SetAsync(CredentialKind kind, Secret secret, AuditEntry audit, CancellationToken cancellationToken);

    /// <summary>Removes the value; the audit row is written in the same transaction.</summary>
    Task ClearAsync(CredentialKind kind, AuditEntry audit, CancellationToken cancellationToken);
}

public sealed record CredentialStatus(CredentialKind Kind, bool IsSet, string? Hint, Actor? UpdatedBy, DateTimeOffset? UpdatedAt);
