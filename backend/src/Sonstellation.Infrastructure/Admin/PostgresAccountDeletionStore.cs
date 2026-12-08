using Microsoft.EntityFrameworkCore;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Admin;
using Sonstellation.Domain.Personal;

namespace Sonstellation.Infrastructure.Admin;

/// <summary>NFR-06 / D-42: the queue of sign-in accounts to remove by hand, and the deleted user's AI usage made anonymous.</summary>
public sealed class PostgresAccountDeletionStore(AdminDbContext db) : IAccountDeletionStore
{
    /// <summary>The bucket a deleted user's AI usage moves to: it names no one, and it is nobody's cap (D-57: a cap is each user's own).</summary>
    public const string DeletedBucket = "deleted";

    public async Task RecordAsync(OidcIdentity identity, string usageBucket, Guid newId, DateTimeOffset at, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(identity);
        ArgumentException.ThrowIfNullOrWhiteSpace(usageBucket);
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO admin.account_deletion (id, issuer, subject, usage_bucket, deleted_at)
            VALUES ({newId}, {identity.Issuer}, {identity.Subject}, {usageBucket}, {at})
            ON CONFLICT (issuer, subject) DO NOTHING
            """, cancellationToken).ConfigureAwait(false);
    }

    public async Task<PendingAccountDeletion?> GetAsync(Guid id, CancellationToken cancellationToken) =>
        await db.AccountDeletions.AsNoTracking().Where(d => d.Id == id)
            .Select(d => new PendingAccountDeletion(d.Id, d.Issuer, d.Subject, d.DeletedAt))
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);

    public async Task<IReadOnlyList<PendingAccountDeletion>> ListPendingAsync(CancellationToken cancellationToken) =>
        await db.AccountDeletions.AsNoTracking().OrderBy(d => d.DeletedAt).ThenBy(d => d.Id)
            .Select(d => new PendingAccountDeletion(d.Id, d.Issuer, d.Subject, d.DeletedAt))
            .ToListAsync(cancellationToken).ConfigureAwait(false);

    public async Task<bool> ResolveAsync(Guid id, AuditEntry audit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(audit);
        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var entry = await db.AccountDeletions.FromSql($"SELECT * FROM admin.account_deletion WHERE id = {id} FOR UPDATE")
            .AsNoTracking().SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (entry is null) return false;
        await db.AiUsage.Where(u => u.Bucket == entry.UsageBucket)
            .ExecuteUpdateAsync(u => u.SetProperty(x => x.Bucket, DeletedBucket), cancellationToken).ConfigureAwait(false);
        await db.AccountDeletions.Where(d => d.Id == id).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        db.Audit.Add(AuditRows.From(audit));
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    public async Task<string> ExportUsageAsync(string usageBucket, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(usageBucket);
        return await db.Database.SqlQuery<string>($"""
            SELECT coalesce(json_agg(json_build_object(
                'requested_at', created_at, 'day', day, 'kind', kind, 'model', model, 'status', status,
                'input_tokens', input_tokens, 'output_tokens', output_tokens, 'cost_eur', coalesce(cost_eur, reserved_eur))
                ORDER BY created_at, request_id), '[]'::json)::text AS "Value"
            FROM admin.ai_usage WHERE bucket = {usageBucket}
            """).SingleAsync(cancellationToken).ConfigureAwait(false);
    }
}
