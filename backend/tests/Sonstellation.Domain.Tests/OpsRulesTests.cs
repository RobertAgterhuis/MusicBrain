using Sonstellation.Domain.Ops;

namespace Sonstellation.Domain.Tests;

/// <summary>Rules job-state-v1, job-chain-v1, disk-check-v1, installation-v1 (ADR 0018); MC/DC over every pair of states.</summary>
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
    [InlineData(0, 0, true, 0)]
    [InlineData(100, 250, true, 250)]
    [InlineData(100, 249, false, 250)]
    [InlineData(1, 3, true, 3)] // 2.5 rounds up: never ask for less than the rule says
    [InlineData(1, 2, false, 3)]
    [InlineData(11_416_941_228, 28_542_353_070, true, 28_542_353_070)] // Discogs releases 2026-12-01
    [InlineData(11_416_941_228, 28_542_353_069, false, 28_542_353_070)]
    public void Disk_check_v1_needs_two_and_a_half_times_the_estimate(long estimate, long free, bool allowed, long required)
    {
        var decision = DiskCheck.Decide(estimate, free);

        Assert.Equal(new DiskDecision(allowed, required, free), decision);
    }

    [Fact]
    public void Disk_check_refuses_an_estimate_that_would_overflow()
    {
        Assert.Equal(new DiskDecision(false, long.MaxValue, long.MaxValue), DiskCheck.Decide(long.MaxValue / 5 + 1, long.MaxValue));
        Assert.True(DiskCheck.Decide(long.MaxValue / 5, long.MaxValue).Allowed);
    }

    [Fact]
    public void Disk_check_refuses_negative_input()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => DiskCheck.Decide(-1, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => DiskCheck.Decide(0, -1));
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
