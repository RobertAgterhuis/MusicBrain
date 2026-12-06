using Microsoft.EntityFrameworkCore;
using Npgsql;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Personal;

namespace Sonstellation.Infrastructure.Personal;

/// <summary>
/// FR-111 on PostgreSQL: <c>personal.ai_consent</c> (forced RLS), one row per grant. A per-user advisory lock orders a grant and a revocation
/// from two tabs; the partial unique index keeps at most one active consent per scope even without it.
/// </summary>
public sealed class PostgresPersonalConsentStore(PersonalSession session) : IPersonalConsentStore
{
    public Task<IReadOnlyList<ScopedConsent>> GetAsync(UserId owner, CancellationToken cancellationToken) =>
        session.AsOwnerAsync(owner, async (db, ct) =>
        {
            var rows = await db.AiConsents.AsNoTracking().ToListAsync(ct).ConfigureAwait(false);
            IReadOnlyList<ScopedConsent> latest = [.. rows.GroupBy(r => r.Scope)
                .Select(g => g.OrderByDescending(r => r.RevokedAt is null).ThenByDescending(r => r.GrantedAt).ThenBy(r => r.Id).First())
                .Select(Record).OfType<ScopedConsent>().OrderBy(c => c.Scope)];
            return latest;
        }, cancellationToken);

    public async Task<ScopedConsent> GrantAsync(UserId owner, ConsentScope scope, Guid newId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var wire = PersonalDataConsent.WireName(scope);
        try
        {
            return await session.AsOwnerAsync(owner, async (db, ct) =>
            {
                await LockAsync(db, owner, ct).ConfigureAwait(false);
                var active = await db.AiConsents.AsNoTracking().SingleOrDefaultAsync(r => r.Scope == wire && r.RevokedAt == null, ct).ConfigureAwait(false);
                if (active is not null) return Record(active)!;
                var row = new AiConsentRow { Id = newId, OwnerId = owner.Value, Scope = wire, GrantedAt = now };
                db.AiConsents.Add(row);
                return Record(row)!;
            }, cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Another request granted the same scope meanwhile: that grant stands.
            return (await GetAsync(owner, cancellationToken).ConfigureAwait(false)).Single(c => c.Scope == scope);
        }
    }

    public Task<bool> RevokeAsync(UserId owner, ConsentScope scope, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var wire = PersonalDataConsent.WireName(scope);
        return session.AsOwnerAsync(owner, async (db, ct) =>
        {
            await LockAsync(db, owner, ct).ConfigureAwait(false);
            var revoked = await db.AiConsents.Where(r => r.Scope == wire && r.RevokedAt == null)
                .ExecuteUpdateAsync(u => u.SetProperty(r => r.RevokedAt, now), ct).ConfigureAwait(false) > 0;
            await db.Narrations.ExecuteDeleteAsync(ct).ConfigureAwait(false);
            return revoked;
        }, cancellationToken);
    }

    private static ScopedConsent? Record(AiConsentRow r) => PersonalDataConsent.FromWireName(r.Scope) is { } scope
        ? new ScopedConsent(r.Id, scope, new AiConsent(r.GrantedAt, r.RevokedAt))
        : null;

    internal static Task<int> LockAsync(PersonalDbContext db, UserId owner, CancellationToken ct) =>
        db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended('ai-consent:' || {owner.Value.ToString("D")}, 0))", ct);
}
