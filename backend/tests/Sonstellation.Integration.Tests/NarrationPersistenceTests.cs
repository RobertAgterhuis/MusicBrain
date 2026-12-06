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
    public async Task Concurrent_reservations_never_take_the_month_over_the_cap()
    {
        var bucket = "cap-" + Guid.NewGuid().ToString("N");
        var monthBefore = await InScope(sp => sp.GetRequiredService<AdminDbContext>().AiUsage
            .Where(u => u.Month == "2027-01" && u.Status != "released").SumAsync(u => u.ReservedEur));
        Assert.Equal(0m, monthBefore);

        var decisions = await Task.WhenAll(Enumerable.Range(0, 20).Select(i => InScope(sp => sp.GetRequiredService<IAiUsageLedger>().TryReserveAsync(
            Reservation(Guid.NewGuid(), $"{bucket}-{i}", 1m, new DateOnly(2027, 1, 3)),
            usage => ModelCallPolicy.MayCallModel(usage, 100, 5m, 1m), CancellationToken.None))));

        Assert.Equal(5, decisions.Count(d => d == CallDecision.Allowed));
        Assert.Equal(15, decisions.Count(d => d == CallDecision.CapReached));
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
