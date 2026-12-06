using Microsoft.EntityFrameworkCore;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Personal;

namespace Sonstellation.Infrastructure.Personal;

/// <summary>FR-090: one account per (issuer, subject), created by the first signed-in request; concurrent first requests meet in the unique index.</summary>
public sealed class PostgresPersonalAccountStore(PersonalSession session) : IPersonalAccountStore
{
    public Task<User> EnsureAsync(OidcIdentity identity, Guid newId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(identity);
        return session.AsIdentityAsync(identity, async (db, ct) =>
        {
            // Insert when new; on a conflict (an existing account, or a concurrent first request) read it. The role has no UPDATE on
            // accounts, and row-level security admits only this identity's row.
            var rows = await db.Database.SqlQuery<AccountKey>($"""
                INSERT INTO personal.user_account (id, issuer, subject, created_at)
                VALUES ({newId}, {identity.Issuer}, {identity.Subject}, {now})
                ON CONFLICT (issuer, subject) DO NOTHING
                RETURNING id, created_at
                """).ToListAsync(ct).ConfigureAwait(false);
            if (rows.Count == 0)
            {
                rows = await db.Database.SqlQuery<AccountKey>($"""
                    SELECT id, created_at FROM personal.user_account WHERE issuer = {identity.Issuer} AND subject = {identity.Subject}
                    """).ToListAsync(ct).ConfigureAwait(false);
            }

            var row = rows.Single();
            return new User(new UserId(row.Id), identity, row.CreatedAt);
        }, cancellationToken);
    }

    public Task<User?> FindAsync(OidcIdentity identity, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(identity);
        return session.AsIdentityAsync(identity, async (db, ct) =>
        {
            var rows = await db.Database.SqlQuery<AccountKey>($"""
                SELECT id, created_at FROM personal.user_account WHERE issuer = {identity.Issuer} AND subject = {identity.Subject}
                """).ToListAsync(ct).ConfigureAwait(false);
            return rows.Count == 0 ? null : new User(new UserId(rows[0].Id), identity, rows[0].CreatedAt);
        }, cancellationToken);
    }

    private sealed record AccountKey(Guid Id, DateTimeOffset CreatedAt);
}
