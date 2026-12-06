using Microsoft.EntityFrameworkCore;
using Npgsql;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Narration;
using Sonstellation.Domain.Personal;
using Sonstellation.Infrastructure.Narration;

namespace Sonstellation.Infrastructure.Personal;

/// <summary>ADR 0011 §5: narrations with personal data in <c>personal.narration</c> (forced RLS), one row per owner and cache key.</summary>
public sealed class PostgresPersonalNarrationStore(PersonalSession session) : IPersonalNarrationStore
{
    /// <summary>
    /// ADR 0011 §5 (security review 3.8, L3): a changed or deleted note or personal link makes the owner's stored personal narrations go too,
    /// in the same unit of work, so no paraphrase of text the owner removed outlives it. Called by the note and mark stores.
    /// </summary>
    internal static Task<int> ForgetAsync(PersonalDbContext db, CancellationToken ct) => db.Narrations.ExecuteDeleteAsync(ct);

    public Task<StoredNarration?> FindAsync(UserId owner, NarrationCacheKey key, CancellationToken cancellationToken) =>
        session.AsOwnerAsync(owner, async (db, ct) =>
        {
            var row = await db.Narrations.AsNoTracking().SingleOrDefaultAsync(r => r.CacheKey == key.Value, ct).ConfigureAwait(false);
            return row is null ? null : new StoredNarration(row.Id, new NarrationCacheKey(row.CacheKey), row.Kind, row.Subject, row.Provider, row.Model,
                row.PromptVersion, row.DataVersion, row.Language, row.InputHash, PostgresNarrationStore.ReadSegments(row.Segments), row.SegmentsDropped,
                row.EvidenceCoverage, row.InputTokens, row.OutputTokens, row.LatencyMs, row.CreatedAt);
        }, cancellationToken);

    public async Task SaveAsync(UserId owner, StoredNarration narration, IReadOnlyList<Guid> consentIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(narration);
        ArgumentNullException.ThrowIfNull(consentIds);
        try
        {
            await session.AsOwnerAsync(owner, async (db, ct) =>
            {
                // A narration made under a consent revoked meanwhile is not kept: the revocation already deleted the others (ADR 0011 §5).
                // The same per-user lock as a grant or revocation, so a revocation cannot commit between this check and the insert.
                await PostgresPersonalConsentStore.LockAsync(db, owner, ct).ConfigureAwait(false);
                var ids = consentIds.ToList();
                var stillActive = await db.AiConsents.CountAsync(c => ids.Contains(c.Id) && c.RevokedAt == null, ct).ConfigureAwait(false);
                if (stillActive != ids.Count) return false;
                db.Narrations.Add(new PersonalNarrationRow
                {
                    Id = narration.Id,
                    OwnerId = owner.Value,
                    CacheKey = narration.Key.Value,
                    Kind = narration.Kind,
                    Subject = narration.Subject,
                    Provider = narration.Provider,
                    Model = narration.Model,
                    PromptVersion = narration.PromptVersion,
                    DataVersion = narration.DataVersion,
                    Language = narration.Language,
                    InputHash = narration.InputHash,
                    Segments = PostgresNarrationStore.WriteSegments(narration.Segments),
                    SegmentsDropped = narration.SegmentsDropped,
                    EvidenceCoverage = narration.EvidenceCoverage,
                    InputTokens = narration.InputTokens,
                    OutputTokens = narration.OutputTokens,
                    LatencyMs = narration.LatencyMs,
                    ConsentIds = [.. ids],
                    CreatedAt = narration.CreatedAt,
                });
                return true;
            }, cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Two concurrent misses for the same owner and key: the first one stays.
        }
    }
}
