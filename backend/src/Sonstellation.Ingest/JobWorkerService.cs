using Sonstellation.Application.Access;
using Sonstellation.Application.Ops;
using Sonstellation.Domain.Ops;
using Sonstellation.Infrastructure.Ingest.Jobs;

namespace Sonstellation.Ingest;

/// <summary>
/// D-50 / ADR 0018 §1: the worker loops, one per lane (rule job-lane-v1): one data job and one control job at a time; an idle loop waits. On shutdown the running
/// job is released (running → queued), so the next start resumes it at its last finished step. At start it removes partial files no
/// unfinished job resumes; once a day it prunes finished jobs older than 90 days (processing register). Between data jobs it measures its
/// disks and enqueues the daily update check when it is due (<see cref="WorkerSchedule"/>, slices 4.3 and 4.4). Between control jobs it gives
/// up the setup client's rights in the identity provider once setup is completed (<see cref="SetupAccessRevoker"/>, ADR 0018 "Review of 4.2").
/// </summary>
internal sealed partial class JobWorkerService(
    JobProcessor processor, DataFolderCleanup cleanup, JobHousekeeping housekeeping, WorkerSchedule schedule, SetupAccessRevoker setupAccess,
    EntryAddressResolver addresses, TimeProvider time, ILogger<JobWorkerService> logger)
    : BackgroundService
{
    private string? _lastRevocationFailure;
    private string? _lastAddressFailure;
    private static readonly TimeSpan IdleDelay = TimeSpan.FromSeconds(5);

    /// <summary>The setup screen waits on control jobs (probe, first administrator): look for them more often.</summary>
    private static readonly TimeSpan ControlIdleDelay = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Host name, process id and a short random part: unique per worker run even when two containers share a host name and a process id (both
    /// are often 1 in a container), and readable in the job row.
    /// </summary>
    private readonly string _workerId = $"{Environment.MachineName}:{Environment.ProcessId}:{Guid.NewGuid().ToString("N")[..8]}";

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        LogStarted(logger, _workerId);
        try
        {
            await cleanup.RemoveOrphanPartsAsync(stoppingToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            return;
        }
#pragma warning disable CA1031 // Clean-up is best effort; the worker starts without it (the operator log has the reason).
        catch (Exception ex)
#pragma warning restore CA1031
        {
            LogCleanupFailed(logger, ex);
        }

        // Rule job-lane-v1 (slice 4.2): one loop per lane, so a probe or the first administrator never waits behind an hours-long download.
        await Task.WhenAll(LoopAsync(JobLane.Data, stoppingToken), LoopAsync(JobLane.Control, stoppingToken)).ConfigureAwait(false);
        LogStopped(logger, _workerId);
    }

    private async Task LoopAsync(JobLane lane, CancellationToken stoppingToken)
    {
        var workerId = $"{_workerId}:{lane.ToString().ToLowerInvariant()}";
        while (!stoppingToken.IsCancellationRequested)
        {
            if (lane == JobLane.Data)
            {
                try
                {
                    // Slices 4.3, 4.4: disk probe and the daily update check. Their failure never keeps a queued job from running.
                    await schedule.RunDueAsync(workerId, stoppingToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
#pragma warning disable CA1031 // The schedule is retried at the next loop; the operator log has the reason.
                catch (Exception ex)
#pragma warning restore CA1031
                {
                    LogScheduleFailed(logger, ex);
                }
            }

            try
            {
                if (lane == JobLane.Data) await housekeeping.RunIfDueAsync(stoppingToken).ConfigureAwait(false);
                if (lane == JobLane.Control)
                {
                    await RevokeSetupAccessIfDueAsync(stoppingToken).ConfigureAwait(false);
                    await ResolveAddressesIfDueAsync(stoppingToken).ConfigureAwait(false);
                }

                if (await processor.RunNextAsync(workerId, lane, stoppingToken).ConfigureAwait(false))
                {
                    // A data job changes the disks a lot (downloads, imports, rebuilt indexes): the admin screen sees it at once.
                    if (lane == JobLane.Data) await schedule.ProbeIfDueAsync(workerId, stoppingToken, force: true).ConfigureAwait(false);
                    continue;
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
#pragma warning disable CA1031 // The loop must survive a database outage; it retries after the idle delay.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                LogLoopFailed(logger, ex, lane);
            }

            try
            {
                await Task.Delay(lane == JobLane.Control ? ControlIdleDelay : IdleDelay, time, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    /// <summary>
    /// S-M2 / C-L9: after setup the worker keeps no rights in the identity provider. Logged once when done, and once per kind of failure (the
    /// revoker itself retries every few minutes and at every worker start).
    /// </summary>
    private async Task RevokeSetupAccessIfDueAsync(CancellationToken stoppingToken)
    {
        var outcome = await setupAccess.RunIfDueAsync(stoppingToken).ConfigureAwait(false);
        switch (outcome.Check)
        {
            case SetupAccessCheck.Revoked:
                LogSetupAccessRevoked(logger);
                break;
            case SetupAccessCheck.Failed when outcome.ErrorCode != _lastRevocationFailure:
                _lastRevocationFailure = outcome.ErrorCode;
                LogSetupAccessNotRevoked(logger, outcome.ErrorCode ?? JobErrorCodes.Unexpected, (int)SetupAccessRevoker.RetryInterval.TotalMinutes);
                break;
            default:
                break;
        }
    }

    /// <summary>
    /// Slice 4.9 (ADR 0021): entries adopted without an address get the one their Keycloak account carries. Counts only — never an address.
    /// A failure is logged once per kind; the resolver itself retries.
    /// </summary>
    private async Task ResolveAddressesIfDueAsync(CancellationToken stoppingToken)
    {
        AddressResolution outcome;
        try
        {
            outcome = await addresses.RunIfDueAsync(stoppingToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            throw;
        }
#pragma warning disable CA1031 // Best effort: a list that cannot be read (a database not migrated yet) never keeps a queued job from running.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            LogAddressLookFailed(logger, ex, (int)EntryAddressResolver.RetryInterval.TotalMinutes);
            return;
        }

        if (outcome.Recorded > 0) LogAddressesRecorded(logger, outcome.Recorded, outcome.Unknown);
        if (outcome.Check == AddressResolutionCheck.Failed && outcome.ErrorCode != _lastAddressFailure)
        {
            _lastAddressFailure = outcome.ErrorCode;
            LogAddressesNotResolved(logger, outcome.ErrorCode ?? JobErrorCodes.Unexpected, (int)EntryAddressResolver.RetryInterval.TotalMinutes);
        }
        else if (outcome.Check == AddressResolutionCheck.Looked)
        {
            _lastAddressFailure = null;
        }
    }

    [LoggerMessage(Level = LogLevel.Information,
        Message = "User list: {Recorded} entries without an address got the one their Keycloak account carries; {Unknown} still have none")]
    private static partial void LogAddressesRecorded(ILogger logger, int recorded, int unknown);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "User list: Keycloak could not be asked for the addresses of entries that have none ({ErrorCode}); trying again every {Minutes} minutes")]
    private static partial void LogAddressesNotResolved(ILogger logger, string errorCode, int minutes);

    [LoggerMessage(Level = LogLevel.Warning, Message = "User list: looking for entries without an address failed; trying again in {Minutes} minutes")]
    private static partial void LogAddressLookFailed(ILogger logger, Exception exception, int minutes);

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Setup is completed and the setup client holds no rights in Keycloak (checked with a fresh token)")]
    private static partial void LogSetupAccessRevoked(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Setup is completed, but the setup client's rights in Keycloak could not be given up or checked ({ErrorCode}); trying again every {Minutes} minutes and at the next worker start. identity_refused: Keycloak does not know the secret in SONSTELLATION_SETUP_CLIENT_SECRET (a realm imported before the setup client existed has nothing to revoke). To settle it by hand: remove the realm-management roles of the service account of client sonstellation-setup in the Keycloak console.")]
    private static partial void LogSetupAccessNotRevoked(ILogger logger, string errorCode, int minutes);

    [LoggerMessage(Level = LogLevel.Information, Message = "Worker {WorkerId} started")]
    private static partial void LogStarted(ILogger logger, string workerId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Worker {WorkerId} stopped")]
    private static partial void LogStopped(ILogger logger, string workerId);

    [LoggerMessage(Level = LogLevel.Error, Message = "Worker loop {Lane} failed; retrying")]
    private static partial void LogLoopFailed(ILogger logger, Exception exception, JobLane lane);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Worker schedule (disk probe, daily update check) failed; retrying at the next loop")]
    private static partial void LogScheduleFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Worker start: removing partial files failed; continuing without")]
    private static partial void LogCleanupFailed(ILogger logger, Exception exception);
}
