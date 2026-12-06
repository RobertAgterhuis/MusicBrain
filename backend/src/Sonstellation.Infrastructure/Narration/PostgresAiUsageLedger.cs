using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Narration;
using Sonstellation.Infrastructure.Admin;

namespace Sonstellation.Infrastructure.Narration;

/// <summary>
/// NFR-08 / ADR 0007 §7: the ledger in <c>admin.ai_usage</c>. A reservation reads the counts and writes its row inside one transaction that
/// holds a transaction-scoped advisory lock, so two concurrent requests are decided one after the other (no double spending of the last
/// euro). The request id is the key: a request that reserves twice gets its first decision back without a second row.
/// </summary>
public sealed class PostgresAiUsageLedger(AdminDbContext db, TimeProvider time) : IAiUsageLedger
{
    /// <summary>Arbitrary but fixed: the advisory-lock key of the ledger.</summary>
    private const long LockKey = 0x5A_4C_45_44_47_45_52; // "ZLEDGER"

    private const string Reserved = "reserved";
    private const string Settled = "settled";
    private const string Released = "released";

    public async Task<CallDecision> TryReserveAsync(UsageReservation reservation, Func<UsageSnapshot, CallDecision> decide,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(reservation);
        ArgumentNullException.ThrowIfNull(decide);
        var month = Month(reservation.Day);
        var strategy = db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async ct =>
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
            await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({LockKey})", ct).ConfigureAwait(false);
            if (await db.AiUsage.AsNoTracking().AnyAsync(u => u.RequestId == reservation.RequestId, ct).ConfigureAwait(false))
            {
                return CallDecision.Allowed;
            }

            var callsToday = await db.AiUsage.AsNoTracking()
                .CountAsync(u => u.Bucket == reservation.Bucket && u.Day == reservation.Day && u.Kind == reservation.Kind && u.Status != Released, ct)
                .ConfigureAwait(false);
            var spent = await db.AiUsage.AsNoTracking()
                .Where(u => u.Month == month && u.Status != Released)
                .SumAsync(u => u.Status == Settled ? (u.CostEur ?? 0m) : u.ReservedEur, ct).ConfigureAwait(false);
            var decision = decide(new UsageSnapshot(callsToday, spent));
            if (decision == CallDecision.Allowed)
            {
                db.AiUsage.Add(new AiUsageRow
                {
                    RequestId = reservation.RequestId,
                    Bucket = reservation.Bucket,
                    Day = reservation.Day,
                    Month = month,
                    Kind = reservation.Kind,
                    Model = reservation.Model,
                    Status = Reserved,
                    ReservedEur = reservation.ReservedEur,
                    CreatedAt = reservation.At,
                });
                await db.SaveChangesAsync(ct).ConfigureAwait(false);
            }

            await tx.CommitAsync(ct).ConfigureAwait(false);
            db.ChangeTracker.Clear();
            return decision;
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task SettleAsync(Guid requestId, ModelUsage usage, decimal costEur, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(usage);
        var at = time.GetUtcNow();
        await db.AiUsage.Where(u => u.RequestId == requestId && u.Status == Reserved).ExecuteUpdateAsync(s => s
            .SetProperty(u => u.Status, Settled)
            .SetProperty(u => u.CostEur, costEur)
            .SetProperty(u => u.InputTokens, usage.InputTokens)
            .SetProperty(u => u.OutputTokens, usage.OutputTokens)
            .SetProperty(u => u.SettledAt, at), cancellationToken).ConfigureAwait(false);
    }

    public async Task ReleaseAsync(Guid requestId, CancellationToken cancellationToken) =>
        await db.AiUsage.Where(u => u.RequestId == requestId && u.Status == Reserved)
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.Status, Released).SetProperty(u => u.SettledAt, time.GetUtcNow()), cancellationToken).ConfigureAwait(false);

    public static string Month(DateOnly day) => day.ToString("yyyy-MM", CultureInfo.InvariantCulture);
}
