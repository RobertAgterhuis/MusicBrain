using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Narration;
using Sonstellation.Infrastructure.Admin;

namespace Sonstellation.Infrastructure.Narration;

/// <summary>
/// NFR-08 / ADR 0007 §7 / D-57: the ledger in <c>admin.ai_usage</c>, counted per caller. A reservation reads the caller's own counts and
/// writes its row inside one transaction that holds a transaction-scoped advisory lock on the caller's bucket, so two concurrent requests
/// of one user are decided one after the other (no double spending of their last euro) while other users are not held up. The request id
/// is the key: a request that reserves twice gets its first decision back without a second row.
/// <para>
/// The table stays in schema <c>admin</c> (it is not under row-level security): every read here filters on one bucket, and the bucket
/// comes from the caller's validated token, never from a request. A user's rows are exported and made anonymous with their account (NFR-06).
/// </para>
/// </summary>
public sealed class PostgresAiUsageLedger(AdminDbContext db, TimeProvider time) : IAiUsageLedger
{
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
            await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended('ai-usage:' || {reservation.Bucket}, 0))", ct)
                .ConfigureAwait(false);
            if (await db.AiUsage.AsNoTracking().AnyAsync(u => u.RequestId == reservation.RequestId, ct).ConfigureAwait(false))
            {
                return CallDecision.Allowed;
            }

            var callsToday = await db.AiUsage.AsNoTracking()
                .CountAsync(u => u.Bucket == reservation.Bucket && u.Day == reservation.Day && u.Kind == reservation.Kind && u.Status != Released, ct)
                .ConfigureAwait(false);
            // D-57: only this caller's own spend counts against their own cap; nobody else's usage is read.
            var spent = await db.AiUsage.AsNoTracking()
                .Where(u => u.Bucket == reservation.Bucket && u.Month == month && u.Status != Released)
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

    public async Task<UsageSummary> GetUsageAsync(string bucket, DateOnly day, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(bucket);
        var month = Month(day);
        var rows = await db.AiUsage.AsNoTracking()
            .Where(u => u.Bucket == bucket && u.Month == month && u.Status != Released)
            .GroupBy(u => u.Kind)
            .Select(g => new
            {
                Kind = g.Key,
                CallsToday = g.Count(u => u.Day == day),
                CallsThisMonth = g.Count(),
                InputTokens = g.Sum(u => u.InputTokens ?? 0),
                OutputTokens = g.Sum(u => u.OutputTokens ?? 0),
                CostEur = g.Sum(u => u.Status == Settled ? (u.CostEur ?? 0m) : u.ReservedEur),
            })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var lines = rows.OrderBy(r => r.Kind, StringComparer.Ordinal)
            .Select(r => new UsageLine(r.Kind, r.CallsToday, r.CallsThisMonth, r.InputTokens, r.OutputTokens, r.CostEur)).ToList();
        return new UsageSummary(month, lines.Sum(l => l.CostEur), lines);
    }

    public static string Month(DateOnly day) => day.ToString("yyyy-MM", CultureInfo.InvariantCulture);
}
