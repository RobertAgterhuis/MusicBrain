using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Admin;
using Secret = Sonstellation.Domain.Common.Secret;

namespace Sonstellation.Infrastructure.Admin;

/// <summary>
/// ADR 0009 §3: credentials encrypted with Data Protection, one purpose per kind (<c>Sonstellation.Credentials.{Kind}.v1</c>), so a ciphertext
/// copied to another kind's row does not decrypt. The value never leaves this class except through <see cref="GetAsync"/>.
/// </summary>
public sealed partial class DataProtectionCredentialStore(AdminDbContext db, IDataProtectionProvider protection, ILogger<DataProtectionCredentialStore> log)
    : ICredentialStore
{
    public static string Purpose(CredentialKind kind) => $"Sonstellation.Credentials.{kind}.v1";

    public async Task<Secret?> GetAsync(CredentialKind kind, CancellationToken cancellationToken)
    {
        var wire = kind.WireName();
        var row = await db.Credentials.AsNoTracking().SingleOrDefaultAsync(c => c.Kind == wire, cancellationToken).ConfigureAwait(false);
        if (row is null) return null;
        try
        {
            return Secret.Create(protection.CreateProtector(Purpose(kind)).Unprotect(row.Ciphertext));
        }
        catch (CryptographicException)
        {
            // ADR 0009 consequences: a lost key ring makes stored credentials unreadable; they must be re-entered. Never log the ciphertext.
            LogUnreadable(log, wire);
            return null;
        }
    }

    public async Task<IReadOnlyList<CredentialStatus>> GetStatusAsync(CancellationToken cancellationToken)
    {
        var rows = await db.Credentials.AsNoTracking()
            .Select(c => new { c.Kind, c.Hint, c.UpdatedBySubject, c.UpdatedByName, c.UpdatedAt })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return AdminWireNames.AllKinds.Select(kind =>
        {
            var row = rows.SingleOrDefault(r => r.Kind == kind.WireName());
            return row is null
                ? new CredentialStatus(kind, false, null, null, null)
                : new CredentialStatus(kind, true, row.Hint, new Actor(row.UpdatedBySubject, row.UpdatedByName), row.UpdatedAt);
        }).ToList();
    }

    public async Task SetAsync(CredentialKind kind, Secret secret, AuditEntry audit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(secret);
        ArgumentNullException.ThrowIfNull(audit);
        var ciphertext = protection.CreateProtector(Purpose(kind)).Protect(secret.Reveal());
        try
        {
            await WriteAsync(kind, ciphertext, secret.Hint, audit, cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException ex) when (ex.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation })
        {
            // Two first saves of the same kind at once: the other one inserted the row; ours becomes an update of it (last write wins).
            db.ChangeTracker.Clear();
            await WriteAsync(kind, ciphertext, secret.Hint, audit, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task WriteAsync(CredentialKind kind, string ciphertext, string? hint, AuditEntry audit, CancellationToken cancellationToken)
    {
        var wire = kind.WireName();
        var row = await db.Credentials.SingleOrDefaultAsync(c => c.Kind == wire, cancellationToken).ConfigureAwait(false);
        if (row is null)
        {
            row = new CredentialRow { Kind = wire, Ciphertext = ciphertext, UpdatedBySubject = audit.Actor.Subject };
            db.Credentials.Add(row);
        }

        row.Ciphertext = ciphertext;
        row.Hint = hint;
        row.UpdatedBySubject = audit.Actor.Subject;
        row.UpdatedByName = audit.Actor.Name;
        row.UpdatedAt = audit.At;
        db.Audit.Add(AuditRows.From(audit));
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task ClearAsync(CredentialKind kind, AuditEntry audit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(audit);
        var wire = kind.WireName();
        var row = await db.Credentials.SingleOrDefaultAsync(c => c.Kind == wire, cancellationToken).ConfigureAwait(false);
        if (row is not null) db.Credentials.Remove(row);
        db.Audit.Add(AuditRows.From(audit));
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Stored credential '{Kind}' cannot be decrypted (key ring changed?); it must be re-entered.")]
    private static partial void LogUnreadable(ILogger logger, string kind);
}
