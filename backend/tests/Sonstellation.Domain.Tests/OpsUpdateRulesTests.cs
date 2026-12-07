using Sonstellation.Domain.Ops;

namespace Sonstellation.Domain.Tests;

/// <summary>
/// Rules source-release-v1, update-check-schedule-v1, large-delete-override-v1 (slice 4.3), maintenance-v1 (slice 4.4), job-chain-v2's chains
/// of one job and disk-check-v2's demand helpers (ADR 0018, "Slices 4.3 and 4.4"). MC/DC on every decision.
/// </summary>
public sealed class OpsUpdateRulesTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 7, 12, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(DataSource.MusicBrainz, "20261205-002220", "2026-12-05T00:22:20Z")]
    [InlineData(DataSource.MusicBrainz, "2026-12-02 00:22:34.348957+00 (schema 31)", "2026-12-02T00:22:34Z")]
    [InlineData(DataSource.MusicBrainz, "2026-12-02 00:22:34.348957+00", "2026-12-02T00:22:34Z")]
    [InlineData(DataSource.MusicBrainz, "2026-12-02 00:22:34+00", "2026-12-02T00:22:34Z")]
    [InlineData(DataSource.Discogs, "20261201", "2026-12-01T00:00:00Z")]
    public void Release_names_give_their_date_in_utc(DataSource source, string name, string expected) =>
        Assert.Equal(DateTimeOffset.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), SourceReleases.ReleasedAt(source, name));

    [Theory]
    [InlineData(DataSource.MusicBrainz, null)]
    [InlineData(DataSource.MusicBrainz, "20261205")]
    [InlineData(DataSource.MusicBrainz, "20261305-002220")]
    [InlineData(DataSource.MusicBrainz, " 20261205-002220")]
    [InlineData(DataSource.MusicBrainz, "20261205-002220\n")]
    [InlineData(DataSource.MusicBrainz, "2026-12-02 00:22:34+01")]
    [InlineData(DataSource.MusicBrainz, "2026-12-02 00:22:34.348957+00 (schema x)")]
    [InlineData(DataSource.MusicBrainz, "x2026-12-02 00:22:34+00")]
    [InlineData(DataSource.MusicBrainz, "2026-13-02 00:22:34+00")]
    [InlineData(DataSource.Discogs, "20261205-002220")]
    [InlineData(DataSource.Discogs, "2026120")]
    [InlineData(DataSource.Discogs, "20261301")]
    [InlineData(DataSource.Discogs, "x20261201")]
    [InlineData(DataSource.Discogs, "20261201x")]
    [InlineData(DataSource.Wikimedia, "20261201")]
    public void Unknown_release_names_give_no_date(DataSource source, string? name) => Assert.Null(SourceReleases.ReleasedAt(source, name));

    public static TheoryData<DataSource, DateTimeOffset?, DateTimeOffset?, UpdateAdvice> Advice() => new()
    {
        // Nothing installed decides first, whatever is published.
        { DataSource.MusicBrainz, null, Now, UpdateAdvice.NotInstalled },
        { DataSource.Wikimedia, null, null, UpdateAdvice.NotInstalled },
        // Wikimedia: 30 days after the last fetch, never by a published release.
        { DataSource.Wikimedia, Now.AddDays(-30), null, UpdateAdvice.UpdateAvailable },
        { DataSource.Wikimedia, Now.AddDays(-30).AddSeconds(1), Now.AddDays(1), UpdateAdvice.UpToDate },
        // No successful check yet.
        { DataSource.MusicBrainz, Now, null, UpdateAdvice.Unknown },
        { DataSource.Discogs, Now, null, UpdateAdvice.Unknown },
        // MusicBrainz: the dump's TIMESTAMP is a second after its folder name; more than an hour later is a new dump.
        { DataSource.MusicBrainz, Now.AddSeconds(1), Now, UpdateAdvice.UpToDate },
        { DataSource.MusicBrainz, Now, Now.AddHours(1), UpdateAdvice.UpToDate },
        { DataSource.MusicBrainz, Now, Now.AddHours(1).AddSeconds(1), UpdateAdvice.UpdateAvailable },
        // Discogs: a later date.
        { DataSource.Discogs, Now, Now, UpdateAdvice.UpToDate },
        { DataSource.Discogs, Now, Now.AddSeconds(1), UpdateAdvice.UpdateAvailable },
        { DataSource.Discogs, Now, Now.AddDays(-31), UpdateAdvice.UpToDate },
    };

    [Theory]
    [MemberData(nameof(Advice))]
    public void Source_release_v1_advises_per_source(DataSource source, DateTimeOffset? installed, DateTimeOffset? available, UpdateAdvice advice) =>
        Assert.Equal(advice, SourceReleases.Advise(source, installed, available, Now));

    [Theory]
    [InlineData(0d, 86_400)]
    [InlineData(0.5d, 86_400 + 1_800)]
    [InlineData(0.99999d, 86_400 + 3_599)]
    public void A_check_is_followed_by_the_next_a_day_plus_up_to_an_hour_later(double jitter, int seconds) =>
        Assert.Equal(TimeSpan.FromSeconds(seconds), UpdateSchedule.NextAfter(jitter));

    [Theory]
    [InlineData(-0.0001d)]
    [InlineData(1d)]
    public void Jitter_outside_zero_to_one_is_refused(double jitter) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => UpdateSchedule.NextAfter(jitter));

    [Fact]
    public void Schedule_constants_are_the_recorded_ones()
    {
        Assert.Equal("update-check", UpdateSchedule.Name);
        Assert.Equal(TimeSpan.FromMinutes(15), UpdateSchedule.RetryWhenBusy);
        Assert.Equal("update-check-schedule-v1", UpdateSchedule.Version);
        Assert.Equal("source-release-v1", SourceReleases.Version);
        Assert.Equal("large-delete-override-v1", LargeDeleteOverride.Version);
        Assert.Equal("maintenance-v1", MaintenanceRules.Version);
        Assert.Equal("job-chain-v2", JobChain.Version);
    }

    [Theory]
    [InlineData(false, new DataSource[0], new DataSource[0], true)]
    [InlineData(false, new[] { DataSource.Discogs }, new[] { DataSource.MusicBrainz }, true)]
    [InlineData(true, new[] { DataSource.Discogs }, new DataSource[0], false)]
    [InlineData(true, new[] { DataSource.Discogs }, new[] { DataSource.MusicBrainz }, false)]
    [InlineData(true, new[] { DataSource.Discogs, DataSource.MusicBrainz }, new[] { DataSource.MusicBrainz }, true)]
    public void The_large_delete_override_needs_a_chosen_source_whose_last_import_was_refused(
        bool requested, DataSource[] chosen, DataSource[] failures, bool valid) =>
        Assert.Equal(valid, LargeDeleteOverride.IsValid(requested, chosen, failures.ToHashSet()));

    [Theory]
    [InlineData(true, DataSource.MusicBrainz, true)]
    [InlineData(false, DataSource.MusicBrainz, false)]
    [InlineData(true, DataSource.Discogs, false)]
    public void The_override_lifts_the_guard_only_for_the_refused_source(bool requested, DataSource source, bool applies) =>
        Assert.Equal(applies, LargeDeleteOverride.AppliesTo(source, requested, new HashSet<DataSource> { DataSource.MusicBrainz }));

    [Fact]
    public void The_override_rules_refuse_null()
    {
        Assert.Throws<ArgumentNullException>(() => LargeDeleteOverride.IsValid(false, null!, new HashSet<DataSource>()));
        Assert.Throws<ArgumentNullException>(() => LargeDeleteOverride.IsValid(false, [], null!));
        Assert.Throws<ArgumentNullException>(() => LargeDeleteOverride.AppliesTo(DataSource.Discogs, true, null!));
    }

    [Theory]
    [InlineData(JobKind.Maintenance)]
    [InlineData(JobKind.UpdateCheck)]
    public void Maintenance_and_update_checks_run_as_a_chain_of_one(JobKind kind) =>
        Assert.Equal([new JobPlan(0, kind, null)], JobChain.Alone(kind));

    [Theory]
    [InlineData(JobKind.Download)]
    [InlineData(JobKind.Import)]
    public void Downloads_and_imports_never_run_alone(JobKind kind) =>
        Assert.StartsWith("Only maintenance and update checks run alone.", Assert.Throws<ArgumentOutOfRangeException>(() => JobChain.Alone(kind)).Message, StringComparison.Ordinal);

    [Fact]
    public void A_source_update_demands_its_download_and_import()
    {
        Assert.Equal(DiskCheck.ForDownload(100, extracts: true), DiskCheck.ForSource(DataSource.MusicBrainz, 100));
        Assert.Equal(DiskCheck.ForDownload(100, extracts: false), DiskCheck.ForSource(DataSource.Discogs, 100));
        Assert.Equal(DiskCheck.ForDownload(DiskCheck.WikimediaSnapshotEstimate, extracts: false), DiskCheck.ForSource(DataSource.Wikimedia, 5));
        Assert.Equal(1L << 30, DiskCheck.WikimediaSnapshotEstimate);
    }

    [Fact]
    public void Demands_add_up_and_saturate()
    {
        Assert.Equal(new DiskDemand(0, 0), DiskCheck.Sum([]));
        Assert.Equal(new DiskDemand(5, 12), DiskCheck.Sum([new DiskDemand(2, 3), new DiskDemand(3, 9)]));
        Assert.Equal(new DiskDemand(long.MaxValue, long.MaxValue),
            DiskCheck.Sum([new DiskDemand(long.MaxValue - 1, long.MaxValue - 1), new DiskDemand(2, 2)]));
        Assert.Throws<ArgumentNullException>(() => DiskCheck.Sum(null!));
    }

    [Fact]
    public void A_rebuild_needs_a_second_copy_of_the_index_on_the_database_disk()
    {
        Assert.Equal(new DiskDemand(0, 4096), DiskCheck.ForReindex(4096));
        Assert.Throws<ArgumentOutOfRangeException>(() => DiskCheck.ForReindex(-1));
    }

    [Theory]
    // MC/DC: bytes below the minimum (share met) → no; share below the percentage (bytes met) → no; both met → yes; boundaries exact.
    [InlineData(1000, 299, 0, false)]
    [InlineData(1000, 300, 0, true)]
    [InlineData(1000, 300, 301, false)]
    [InlineData(1000, 301, 301, true)]
    [InlineData(1000, 1000, 0, true)]
    [InlineData(0, 0, 0, false)]
    [InlineData(1000, -1, 0, false)]
    public void An_index_is_rebuilt_when_its_bloat_reaches_both_the_share_and_the_bytes(long size, long bloat, long minBytes, bool rebuild) =>
        Assert.Equal(rebuild, MaintenanceRules.NeedsReindex(size, bloat, new ReindexThreshold(30, minBytes)));

    [Fact]
    public void The_default_threshold_is_thirty_percent_and_64_mib()
    {
        Assert.Equal(new ReindexThreshold(30, 64L * 1024 * 1024), ReindexThreshold.Default);
        Assert.False(MaintenanceRules.NeedsReindex(1L << 30, (64L << 20) - 1, ReindexThreshold.Default with { Percent = 1 }));
        Assert.True(MaintenanceRules.NeedsReindex(1L << 30, 64L << 20, ReindexThreshold.Default with { Percent = 1 }));
        Assert.Throws<ArgumentNullException>(() => MaintenanceRules.NeedsReindex(1, 1, null!));
        Assert.Throws<ArgumentOutOfRangeException>(() => MaintenanceRules.NeedsReindex(-1, 1, ReindexThreshold.Default));
    }

    [Fact]
    public void The_reindex_share_does_not_overflow_on_huge_indexes() =>
        Assert.True(MaintenanceRules.NeedsReindex(long.MaxValue, long.MaxValue / 2, new ReindexThreshold(30, 0)));

    [Theory]
    [InlineData("artist_pkey_ccnew", false, true)]
    [InlineData("artist_pkey_ccnew1", false, true)]
    [InlineData("artist_pkey_ccold", false, true)]
    [InlineData("artist_pkey_ccold12", false, true)]
    [InlineData("artist_pkey_ccnew", true, false)]
    [InlineData("artist_pkey", false, false)]
    [InlineData("artist_ccnew_pkey", false, false)]
    [InlineData("artist_pkey_ccnewx", false, false)]
    [InlineData("artist_pkey_ccmid", false, false)]
    public void Only_invalid_indexes_named_like_a_failed_concurrent_rebuild_are_leftovers(string name, bool valid, bool leftover) =>
        Assert.Equal(leftover, MaintenanceRules.IsLeftover(name, valid));

    [Fact]
    public void Leftover_check_refuses_null() => Assert.Throws<ArgumentNullException>(() => MaintenanceRules.IsLeftover(null!, true));

    [Theory]
    [InlineData("catalog", true)]
    [InlineData("Catalog", false)]
    [InlineData("personal", false)]
    [InlineData("admin", false)]
    [InlineData("ops", false)]
    public void Maintenance_touches_the_catalogue_only(string schema, bool allowed) => Assert.Equal(allowed, MaintenanceRules.MayMaintain(schema));
}
