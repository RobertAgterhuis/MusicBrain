using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Catalog;
using Sonstellation.Domain.Narration;
using Sonstellation.Infrastructure.Admin;

namespace Sonstellation.Integration.Tests;

/// <summary>NFR-08 ledger and AI-05 cache on Postgres: concurrent reservations never overspend, request ids are idempotent, the first narration of a key wins.</summary>
[Trait("Category", "Docker")]
public sealed class NarrationPersistenceTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static readonly DateOnly Day = new(2026, 12, 5);

    private async Task<T> InScope<T>(Func<IServiceProvider, Task<T>> work)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await work(scope.ServiceProvider);
    }

    private static UsageReservation Reservation(Guid id, string bucket, decimal eur, DateOnly? day = null) =>
        new(id, bucket, day ?? Day, "path", "m", eur, new DateTimeOffset(2026, 12, 5, 12, 0, 0, TimeSpan.Zero));

    [Fact]
    public async Task Concurrent_reservations_of_one_user_never_take_their_month_over_their_own_cap()
    {
        var bucket = "user:cap-" + Guid.NewGuid().ToString("N");
        var day = new DateOnly(2027, 1, 3);

        var decisions = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => InScope(sp => sp.GetRequiredService<IAiUsageLedger>().TryReserveAsync(
            Reservation(Guid.NewGuid(), bucket, 1m, day),
            usage => ModelCallPolicy.MayCallModel(usage, 100, 5m, 1m), CancellationToken.None))));

        Assert.Equal(5, decisions.Count(d => d == CallDecision.Allowed));
        Assert.Equal(15, decisions.Count(d => d == CallDecision.CapReached));
    }

    // D-57: a cap is a user's own. What others spend is neither read nor counted, in the same month and on the same day.
    [Fact]
    public async Task Another_users_spending_never_counts_against_my_cap_and_my_usage_lists_only_mine()
    {
        var mine = "user:mine-" + Guid.NewGuid().ToString("N");
        var theirs = "user:theirs-" + Guid.NewGuid().ToString("N");
        var day = new DateOnly(2027, 2, 3);
        var seen = new List<UsageSnapshot>();
        CallDecision Decide(UsageSnapshot u)
        {
            lock (seen) seen.Add(u);
            return ModelCallPolicy.MayCallModel(u, 100, 5m, 1m);
        }

        for (var i = 0; i < 30; i++)
        {
            Assert.Equal(CallDecision.Allowed, await InScope(sp => sp.GetRequiredService<IAiUsageLedger>().TryReserveAsync(
                Reservation(Guid.NewGuid(), theirs, 1m, day), _ => CallDecision.Allowed, default)));
        }

        var first = Guid.NewGuid();
        Assert.Equal(CallDecision.Allowed, await InScope(sp => sp.GetRequiredService<IAiUsageLedger>().TryReserveAsync(Reservation(first, mine, 1m, day), Decide, default)));
        Assert.Equal(new UsageSnapshot(0, 0m), Assert.Single(seen));
        await InScope(async sp => { await sp.GetRequiredService<IAiUsageLedger>().SettleAsync(first, new ModelUsage(1000, 200), 0.25m, default); return 0; });
        var released = Guid.NewGuid();
        await InScope(sp => sp.GetRequiredService<IAiUsageLedger>().TryReserveAsync(Reservation(released, mine, 1m, day), Decide, default));
        await InScope(async sp => { await sp.GetRequiredService<IAiUsageLedger>().ReleaseAsync(released, default); return 0; });
        await InScope(sp => sp.GetRequiredService<IAiUsageLedger>().TryReserveAsync(
            new UsageReservation(Guid.NewGuid(), mine, day.AddDays(1), "query", "m", 0.5m, DateTimeOffset.UnixEpoch), Decide, default));
        Assert.Equal(new UsageSnapshot(0, 0.25m), seen[^1]); // another kind today: its own daily count; the month's spend is all of mine

        var usage = await InScope(sp => sp.GetRequiredService<IAiUsageLedger>().GetUsageAsync(mine, day, default));
        Assert.Equal(("2027-02", 0.75m), (usage.Month, usage.SpentEur));
        Assert.Equal([new UsageLine("path", 1, 1, 1000, 200, 0.25m), new UsageLine("query", 0, 1, 0, 0, 0.5m)], usage.Lines);
        Assert.Equal(30m, (await InScope(sp => sp.GetRequiredService<IAiUsageLedger>().GetUsageAsync(theirs, day, default))).SpentEur);
        Assert.Empty((await InScope(sp => sp.GetRequiredService<IAiUsageLedger>().GetUsageAsync("user:nobody-" + Guid.NewGuid(), day, default))).Lines);
        await Assert.ThrowsAnyAsync<ArgumentException>(() => InScope(sp => sp.GetRequiredService<IAiUsageLedger>().GetUsageAsync(" ", day, default)));
    }

    [Fact]
    public async Task Daily_quota_counts_this_bucket_today_and_ignores_released_calls()
    {
        var bucket = "quota-" + Guid.NewGuid().ToString("N");
        var seen = new List<int>();
        CallDecision Decide(UsageSnapshot u)
        {
            seen.Add(u.CallsToday);
            return ModelCallPolicy.MayCallModel(u, 2, 1000m, 0.01m);
        }

        var first = Guid.NewGuid();
        Assert.Equal(CallDecision.Allowed, await InScope(sp => sp.GetRequiredService<IAiUsageLedger>().TryReserveAsync(Reservation(first, bucket, 0.01m), Decide, default)));
        await InScope(async sp => { await sp.GetRequiredService<IAiUsageLedger>().ReleaseAsync(first, default); return 0; });
        Assert.Equal(CallDecision.Allowed, await InScope(sp => sp.GetRequiredService<IAiUsageLedger>().TryReserveAsync(Reservation(Guid.NewGuid(), bucket, 0.01m), Decide, default)));
        Assert.Equal(CallDecision.Allowed, await InScope(sp => sp.GetRequiredService<IAiUsageLedger>().TryReserveAsync(Reservation(Guid.NewGuid(), bucket, 0.01m), Decide, default)));
        Assert.Equal(CallDecision.QuotaReached, await InScope(sp => sp.GetRequiredService<IAiUsageLedger>().TryReserveAsync(Reservation(Guid.NewGuid(), bucket, 0.01m), Decide, default)));
        Assert.Equal(CallDecision.Allowed, await InScope(sp => sp.GetRequiredService<IAiUsageLedger>().TryReserveAsync(
            Reservation(Guid.NewGuid(), bucket, 0.01m, Day.AddDays(1)), Decide, default)));
        Assert.Equal([0, 0, 1, 2, 0], seen);
    }

    [Fact]
    public async Task A_request_id_reserves_once_and_settles_to_the_actual_cost()
    {
        var id = Guid.NewGuid();
        var calls = 0;
        CallDecision Decide(UsageSnapshot _)
        {
            calls++;
            return CallDecision.Allowed;
        }

        await InScope(sp => sp.GetRequiredService<IAiUsageLedger>().TryReserveAsync(Reservation(id, "idem", 0.5m), Decide, default));
        Assert.Equal(CallDecision.Allowed, await InScope(sp => sp.GetRequiredService<IAiUsageLedger>().TryReserveAsync(Reservation(id, "idem", 0.5m), Decide, default)));
        Assert.Equal(1, calls);

        await InScope(async sp => { await sp.GetRequiredService<IAiUsageLedger>().SettleAsync(id, new ModelUsage(10, 20), 0.0123m, default); return 0; });
        await InScope(async sp => { await sp.GetRequiredService<IAiUsageLedger>().ReleaseAsync(id, default); return 0; });
        var row = await InScope(sp => sp.GetRequiredService<AdminDbContext>().AiUsage.AsNoTracking().SingleAsync(u => u.RequestId == id));
        Assert.Equal(("settled", 0.0123m, 10L, 20L, "2026-12"), (row.Status, row.CostEur, row.InputTokens, row.OutputTokens, row.Month));
        Assert.NotNull(row.SettledAt);
    }

    [Fact]
    public async Task The_first_narration_of_a_key_is_kept_and_read_back_intact()
    {
        var key = NarrationCacheKey.For("path", Guid.NewGuid().ToString("N"), "mb-1", "anthropic", "m", "narration-v1", "en");
        var relation = RelationId.For(SourceId.MusicBrainz, "x", RelationType.MemberOf);
        StoredNarration Narration(string text) => new(Guid.NewGuid(), key, "path", "p", "anthropic", "m", "narration-v1", "mb-1", "en", "hash",
            [new NarrationSegment(0, text, [relation]), new NarrationSegment(null, "Outro.", [relation], ["s1"])], 1, 0.5, 10, 20, 300,
            new DateTimeOffset(2026, 12, 5, 12, 0, 0, TimeSpan.Zero));

        var first = Narration("First.");
        await InScope(async sp => { await sp.GetRequiredService<INarrationStore>().SaveAsync(first, default); return 0; });
        await InScope(async sp => { await sp.GetRequiredService<INarrationStore>().SaveAsync(Narration("Second."), default); return 0; });

        var stored = await InScope(sp => sp.GetRequiredService<INarrationStore>().FindAsync(key, default));
        Assert.NotNull(stored);
        Assert.Equal(first.Id, stored.Id);
        Assert.Equal(["First.", "Outro."], stored.Segments.Select(s => s.Text));
        Assert.Equal([relation], stored.Segments[0].EvidenceRelationIds);
        Assert.Null(stored.Segments[0].EvidenceSnippetIds);
        Assert.Null(stored.Segments[1].HopIndex);
        Assert.Equal(["s1"], stored.Segments[1].SnippetIds);
        Assert.Equal((1, 0.5, 10L, 20L, 300L), (stored.SegmentsDropped, stored.EvidenceCoverage, stored.InputTokens, stored.OutputTokens, stored.LatencyMs));
        Assert.Null(await InScope(sp => sp.GetRequiredService<INarrationStore>().FindAsync(new NarrationCacheKey(new string('0', 64)), default)));
    }
}
