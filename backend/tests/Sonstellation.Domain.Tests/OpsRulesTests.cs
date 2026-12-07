using Sonstellation.Domain.Ops;

namespace Sonstellation.Domain.Tests;

/// <summary>Rules job-state-v1, job-chain-v1, disk-check-v2, delete-guard-v1, installation-v1 (ADR 0018); MC/DC over every pair of states.</summary>
public sealed class OpsRulesTests
{
    private static readonly HashSet<(JobState, JobState)> Allowed =
    [
        (JobState.Queued, JobState.Running),
        (JobState.Queued, JobState.Cancelled),
        (JobState.Running, JobState.Running),
        (JobState.Running, JobState.Queued),
        (JobState.Running, JobState.Succeeded),
        (JobState.Running, JobState.Failed),
        (JobState.Running, JobState.Cancelled),
    ];

    public static TheoryData<JobState, JobState> AllPairs()
    {
        var data = new TheoryData<JobState, JobState>();
        foreach (var from in Enum.GetValues<JobState>())
        {
            foreach (var to in Enum.GetValues<JobState>()) data.Add(from, to);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(AllPairs))]
    public void Job_state_v1_allows_exactly_the_listed_transitions(JobState from, JobState to) =>
        Assert.Equal(Allowed.Contains((from, to)), JobStates.CanMove(from, to));

    [Theory]
    [InlineData(JobState.Queued, false)]
    [InlineData(JobState.Running, false)]
    [InlineData(JobState.Succeeded, true)]
    [InlineData(JobState.Failed, true)]
    [InlineData(JobState.Cancelled, true)]
    public void Final_states_are_succeeded_failed_and_cancelled(JobState state, bool final) => Assert.Equal(final, JobStates.IsFinal(state));

    [Fact]
    public void A_final_state_never_moves() =>
        Assert.All(Enum.GetValues<JobState>().Where(JobStates.IsFinal),
            from => Assert.All(Enum.GetValues<JobState>(), to => Assert.False(JobStates.CanMove(from, to))));

    [Fact]
    public void Chain_runs_musicbrainz_then_wikimedia_then_discogs_then_maintenance_whatever_the_input_order()
    {
        var plan = JobChain.Plan([DataSource.Discogs, DataSource.MusicBrainz, DataSource.Wikimedia, DataSource.Discogs]);

        Assert.Equal(
        [
            new JobPlan(0, JobKind.Download, DataSource.MusicBrainz),
            new JobPlan(1, JobKind.Import, DataSource.MusicBrainz),
            new JobPlan(2, JobKind.Download, DataSource.Wikimedia),
            new JobPlan(3, JobKind.Import, DataSource.Wikimedia),
            new JobPlan(4, JobKind.Download, DataSource.Discogs),
            new JobPlan(5, JobKind.Import, DataSource.Discogs),
            new JobPlan(6, JobKind.Maintenance, null),
        ], plan);
    }

    [Fact]
    public void Chain_of_one_source_is_its_download_import_and_maintenance() =>
        Assert.Equal(
        [
            new JobPlan(0, JobKind.Download, DataSource.Discogs),
            new JobPlan(1, JobKind.Import, DataSource.Discogs),
            new JobPlan(2, JobKind.Maintenance, null),
        ], JobChain.Plan([DataSource.Discogs]));

    [Fact]
    public void Chain_of_nothing_is_empty() => Assert.Empty(JobChain.Plan([]));

    [Fact]
    public void Chain_rules_refuse_null()
    {
        Assert.Throws<ArgumentNullException>(() => JobChain.Plan(null!));
        Assert.Throws<ArgumentNullException>(() => JobChain.IsReady(null!));
        Assert.Throws<ArgumentNullException>(() => JobChain.IsBlocked(null!));
    }

    [Theory]
    [InlineData(new JobState[0], true, false)]
    [InlineData(new[] { JobState.Succeeded, JobState.Succeeded }, true, false)]
    [InlineData(new[] { JobState.Succeeded, JobState.Running }, false, false)]
    [InlineData(new[] { JobState.Queued }, false, false)]
    [InlineData(new[] { JobState.Succeeded, JobState.Failed }, false, true)]
    [InlineData(new[] { JobState.Cancelled, JobState.Succeeded }, false, true)]
    public void A_job_is_ready_only_after_every_earlier_job_succeeded_and_blocked_after_a_failure(JobState[] earlier, bool ready, bool blocked)
    {
        Assert.Equal(ready, JobChain.IsReady(earlier));
        Assert.Equal(blocked, JobChain.IsBlocked(earlier));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(100, 250)]
    [InlineData(1, 3)] // 2.5 rounds up: never ask for less than the rule says
    [InlineData(2, 5)]
    [InlineData(11_416_941_228, 28_542_353_070)] // Discogs releases 2026-12-01
    [InlineData(long.MaxValue / 5, long.MaxValue / 5 * 5 / 2 + 1)]
    [InlineData(long.MaxValue / 5 + 1, long.MaxValue)] // saturates instead of overflowing
    public void Database_growth_is_two_and_a_half_times_the_input_rounded_up(long input, long growth) =>
        Assert.Equal(growth, DiskCheck.DatabaseGrowth(input));

    [Fact]
    public void A_download_needs_its_archive_its_extraction_when_extracted_and_the_growth_of_its_import()
    {
        Assert.Equal(new DiskDemand(100, 250), DiskCheck.ForDownload(100, extracts: false));
        Assert.Equal(new DiskDemand(200, 250), DiskCheck.ForDownload(100, extracts: true));
        Assert.Equal(new DiskDemand(long.MaxValue, long.MaxValue), DiskCheck.ForDownload(long.MaxValue / 2 + 1, extracts: true));
        Assert.Equal(new DiskDemand(long.MaxValue - 1, long.MaxValue), DiskCheck.ForDownload(long.MaxValue / 2, extracts: true));
        Assert.Equal(new DiskDemand(0, 250), DiskCheck.ForImport(100));
    }

    // MC/DC over the three conditions: database free known, shared file system, and (when separate) which disk is short.
    [Theory]
    [InlineData(350, null, false, true, 350, DiskVolume.Shared)] // database disk unknown: both demands on the data disk
    [InlineData(349, null, false, false, 350, DiskVolume.Shared)]
    [InlineData(350, 1_000L, true, true, 350, DiskVolume.Shared)] // one file system (Docker Desktop): counted together
    [InlineData(349, 1_000L, true, false, 350, DiskVolume.Shared)]
    [InlineData(100, 250L, false, true, 250, DiskVolume.Database)] // separate disks: each holds its own share
    [InlineData(99, 1_000L, false, false, 100, DiskVolume.Data)]
    [InlineData(1_000, 249L, false, false, 250, DiskVolume.Database)]
    public void Disk_check_v2_counts_files_and_growth_together_on_one_file_system(
        long dataFree, long? databaseFree, bool shared, bool allowed, long required, DiskVolume disk)
    {
        var decision = DiskCheck.Decide(new DiskDemand(100, 250), new DiskSpaces(dataFree, databaseFree, shared));

        Assert.Equal(new DiskDecision(allowed, required, disk == DiskVolume.Database ? databaseFree!.Value : dataFree, disk), decision);
    }

    [Fact]
    public void Disk_check_refuses_a_demand_that_would_overflow()
    {
        var decision = DiskCheck.Decide(new DiskDemand(long.MaxValue, 1), new DiskSpaces(long.MaxValue, null, false));

        Assert.Equal(new DiskDecision(false, long.MaxValue, long.MaxValue, DiskVolume.Shared), decision);
        Assert.False(DiskCheck.Decide(new DiskDemand(long.MaxValue - 1, 1), new DiskSpaces(long.MaxValue, null, false)).Allowed);
        Assert.True(DiskCheck.Decide(new DiskDemand(long.MaxValue - 2, 1), new DiskSpaces(long.MaxValue, null, false)).Allowed);
        Assert.False(DiskCheck.Decide(new DiskDemand(long.MaxValue, 0), new DiskSpaces(long.MaxValue, long.MaxValue, false)).Allowed);
        Assert.False(DiskCheck.Decide(new DiskDemand(0, long.MaxValue), new DiskSpaces(long.MaxValue, long.MaxValue, false)).Allowed);
    }

    [Fact]
    public void Disk_check_refuses_negative_input()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => DiskCheck.DatabaseGrowth(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => DiskCheck.ForDownload(-1, false));
        Assert.Throws<ArgumentOutOfRangeException>(() => DiskCheck.Decide(new DiskDemand(-1, 0), new DiskSpaces(0, null, false)));
        Assert.Throws<ArgumentOutOfRangeException>(() => DiskCheck.Decide(new DiskDemand(0, -1), new DiskSpaces(0, null, false)));
        Assert.Throws<ArgumentOutOfRangeException>(() => DiskCheck.Decide(new DiskDemand(0, 0), new DiskSpaces(-1, null, false)));
        Assert.Throws<ArgumentOutOfRangeException>(() => DiskCheck.Decide(new DiskDemand(0, 0), new DiskSpaces(0, -1, false)));
        Assert.Throws<ArgumentNullException>(() => DiskCheck.Decide(null!, new DiskSpaces(0, null, false)));
        Assert.Throws<ArgumentNullException>(() => DiskCheck.Decide(new DiskDemand(0, 0), null!));
    }

    [Theory]
    [InlineData(0, 0, false, true)]
    [InlineData(100, 5, false, true)] // exactly 5 % is still allowed
    [InlineData(100, 6, false, false)]
    [InlineData(100, 6, true, true)] // an administrator's explicit override
    [InlineData(19, 1, false, false)] // 5.26 %: no rounding down
    [InlineData(20, 1, false, true)]
    [InlineData(0, 1, false, false)]
    [InlineData(long.MaxValue, long.MaxValue / 20, false, true)] // no overflow on the largest tables
    [InlineData(long.MaxValue, long.MaxValue / 20 + 1, false, false)]
    public void Delete_guard_v1_allows_at_most_five_percent_unless_overridden(long before, long deleted, bool allow, bool allowed) =>
        Assert.Equal(allowed, DeleteGuard.Allows(before, deleted, allow));

    [Fact]
    public void Delete_guard_refuses_negative_counts()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => DeleteGuard.Allows(-1, 0, false));
        Assert.Throws<ArgumentOutOfRangeException>(() => DeleteGuard.Allows(0, -1, true));
    }

    [Theory]
    [InlineData(InstallationPhase.NotStarted, InstallationPhase.NotStarted, true)]
    [InlineData(InstallationPhase.NotStarted, InstallationPhase.InProgress, true)]
    [InlineData(InstallationPhase.NotStarted, InstallationPhase.Completed, true)]
    [InlineData(InstallationPhase.InProgress, InstallationPhase.NotStarted, false)]
    [InlineData(InstallationPhase.InProgress, InstallationPhase.InProgress, true)]
    [InlineData(InstallationPhase.InProgress, InstallationPhase.Completed, true)]
    [InlineData(InstallationPhase.Completed, InstallationPhase.NotStarted, false)]
    [InlineData(InstallationPhase.Completed, InstallationPhase.InProgress, false)]
    [InlineData(InstallationPhase.Completed, InstallationPhase.Completed, true)]
    public void Installation_only_moves_forward_and_never_leaves_completed(InstallationPhase from, InstallationPhase to, bool allowed) =>
        Assert.Equal(allowed, InstallationRules.CanMove(from, to));
}
