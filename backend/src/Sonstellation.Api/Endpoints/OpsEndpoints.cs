using Microsoft.AspNetCore.Http.HttpResults;
using Sonstellation.Api.Authorization;
using Sonstellation.Api.Contracts;
using Sonstellation.Application.Ops;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Ops;
using Sonstellation.Infrastructure.Ops;

namespace Sonstellation.Api.Endpoints;

/// <summary>
/// Slices 4.3 (data updates, D-53) and 4.4 (database maintenance, D-54) for administrators. Mapped inside the admin group (AdminOnly, no-store);
/// the application layer checks the role again and audits every action in the transaction that enqueues it.
/// </summary>
internal static class OpsEndpoints
{
    public static RouteGroupBuilder MapDataOps(this RouteGroupBuilder admin)
    {
        var data = admin.MapGroup("").RequireRight(Domain.Access.AccessRight.RunDataUpdates);
        var database = admin.MapGroup("").RequireRight(Domain.Access.AccessRight.RunMaintenance);
        data.MapGet("/data-status", GetDataStatus).WithName("getDataStatus")
            .WithSummary("Source data: installed against newest published release per source, the worker's disks and what an update needs (slice 4.3).");
        data.MapPost("/data-updates", RequestUpdate).WithName("requestDataUpdate")
            .WithSummary("Update the named sources now: download, import, maintenance. 409 while a chain runs; 422 when the disks are too small.")
            .ProducesProblem(StatusCodes.Status409Conflict)
            .Produces<DiskSpaceProblem>(StatusCodes.Status422UnprocessableEntity, "application/problem+json");
        data.MapPost("/data-status/check", CheckNow).WithName("checkForDataUpdates")
            .WithSummary("Check the sources for new releases now instead of waiting for the daily check. 409 while a chain runs.")
            .ProducesProblem(StatusCodes.Status409Conflict);
        database.MapGet("/database", GetDatabaseStatus).WithName("getDatabaseStatus")
            .WithSummary("Database: size, the worker's disks and the last maintenance run with what it did (slice 4.4).");
        database.MapPost("/database/maintenance", RunMaintenance).WithName("runDatabaseMaintenance")
            .WithSummary("Run database maintenance now (VACUUM ANALYZE, rebuild bloated indexes). 409 while a chain runs.")
            .ProducesProblem(StatusCodes.Status409Conflict);
        return admin;
    }

    private static async Task<Results<Ok<DataStatusResponse>, ValidationProblem>> GetDataStatus(DataUpdateService updates, CancellationToken ct,
        string? sources = null)
    {
        if (!TryParseSources(sources, out var chosen)) return PhaseZero.Invalid(nameof(sources), "A comma-separated list of musicbrainz, wikimedia, discogs.");
        return TypedResults.Ok(ToDto(await updates.GetAsync(chosen, ct)));
    }

    private static async Task<Results<Accepted<EnqueuedChainResponse>, ValidationProblem, ProblemHttpResult, JsonHttpResult<DiskSpaceProblem>>> RequestUpdate(
        DataUpdateService updates, DataUpdateRequest request, CancellationToken ct)
    {
        if (request.Sources is not { Count: > 0 and <= 3 } || !TryParseSources(string.Join(",", request.Sources), out var chosen) || chosen.Count == 0)
        {
            return PhaseZero.Invalid("sources", "Name one or more of musicbrainz, wikimedia, discogs.");
        }

        var result = await updates.RequestUpdateAsync(chosen, request.AllowLargeDelete, ct);
        return result.Outcome switch
        {
            UpdateRequestOutcome.Enqueued => TypedResults.Accepted((string?)null, new EnqueuedChainResponse(result.ChainId!.Value)),
            UpdateRequestOutcome.OverrideNotAllowed => PhaseZero.Invalid("allowLargeDelete",
                $"Only after the last import of a chosen source was refused by delete-guard-v1 ({LargeDeleteOverride.Version})."),
            UpdateRequestOutcome.DiskShort => TypedResults.Json(
                new DiskSpaceProblem("Not enough free disk for this update.", StatusCodes.Status422UnprocessableEntity,
                    $"Rule {DiskCheck.Version} on the worker's last measurement.", result.Disk!.Required, result.Disk.Free, DiskName(result.Disk.Disk)),
                contentType: "application/problem+json", statusCode: StatusCodes.Status422UnprocessableEntity),
            _ => Busy(),
        };
    }

    private static async Task<Results<Accepted<EnqueuedChainResponse>, ProblemHttpResult>> CheckNow(DataUpdateService updates, CancellationToken ct) =>
        await updates.CheckNowAsync(ct) is { } chain ? TypedResults.Accepted((string?)null, new EnqueuedChainResponse(chain)) : Busy();

    private static async Task<Ok<DatabaseStatusResponse>> GetDatabaseStatus(DatabaseStatusService database, CancellationToken ct)
    {
        var s = await database.GetAsync(ct);
        return TypedResults.Ok(new DatabaseStatusResponse(s.DatabaseBytes, ToDto(s.Disk, s.DiskFresh), s.LastMaintenance is { } job ? ToDto(job, s.Report) : null,
            s.ChainRunning));
    }

    private static async Task<Results<Accepted<EnqueuedChainResponse>, ProblemHttpResult>> RunMaintenance(DatabaseStatusService database, CancellationToken ct) =>
        await database.RunNowAsync(ct) is { } chain ? TypedResults.Accepted((string?)null, new EnqueuedChainResponse(chain)) : Busy();

    private static ProblemHttpResult Busy() =>
        TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, title: "Another job chain is still running; try again when it has finished.");

    /// <summary>Null or empty: none chosen. Otherwise each name must be a source; duplicates fold.</summary>
    private static bool TryParseSources(string? text, out IReadOnlyCollection<DataSource> sources)
    {
        var list = new HashSet<DataSource>();
        sources = list;
        if (string.IsNullOrWhiteSpace(text)) return true;
        if (text.Length > 64) return false;
        foreach (var name in text.Split(',', StringSplitOptions.TrimEntries))
        {
            var source = Enum.GetValues<DataSource>().Where(s => s.Name() == name).Select(s => (DataSource?)s).FirstOrDefault();
            if (source is null) return false;
            list.Add(source.Value);
        }

        return true;
    }

    private static DataStatusResponse ToDto(DataStatus s) => new(
        [.. s.Sources.Select(x => new SourceStatusDto(x.Source.Name(), x.InstalledVersion, x.InstalledReleasedAt, x.ImportedAt, x.AvailableVersion,
            x.AvailableReleasedAt, x.AvailableBytes, x.CheckedAt, x.CheckError, AdviceName(x.Advice), x.LastImportError))],
        ToDto(s.Disk, s.DiskFresh),
        new UpdateEstimateDto([.. s.Estimate.Sources.Select(x => x.Name())], s.Estimate.DownloadBytes, s.Estimate.Demand?.Files,
            s.Estimate.Demand?.DatabaseGrowth, s.Estimate.Decision?.Allowed, s.Estimate.Decision?.Required, s.Estimate.Decision?.Free,
            s.Estimate.Decision is { } d ? DiskName(d.Disk) : null, s.Estimate.Duration is { } t ? (long)t.TotalSeconds : null),
        s.Schedule?.NextRunAt,
        s.LastCheckAt,
        s.Chain.Count == 0 ? null : JobEndpoints.ToChain(s.Chain.GroupBy(j => j.ChainId).Single()),
        s.ChainRunning,
        [.. s.GuardFailures.Select(x => new RefusedImportDto(x.Source.Name(), x.Version))]);

    private static DiskProbeDto? ToDto(DiskProbe? p, bool fresh) => p is null ? null
        : new DiskProbeDto(p.ProbedAt, fresh, p.DataFreeBytes, p.DataTotalBytes, p.DatabaseFreeBytes, p.DatabaseTotalBytes, p.Shared, p.VirtualDisk);

    private static MaintenanceRunDto ToDto(JobRecord job, MaintenanceReport? r) => new(job.Id, job.State.Name(), job.ErrorCode, job.RequestedBy,
        job.StartedAt, job.FinishedAt, r?.DurationMilliseconds, r?.TablesVacuumed, r?.IndexesEstimated,
        [.. (r?.Rebuilt ?? []).Select(x => new RebuiltIndexDto(x.Index, x.BytesBefore, x.BytesAfter, x.EstimatedBloatBytes))],
        [.. (r?.Skipped ?? []).Select(x => new SkippedIndexDto(x.Index, x.Bytes, x.EstimatedBloatBytes, x.Reason))],
        [.. r?.DroppedLeftovers ?? []], r?.ThresholdPercent, r?.ThresholdBytes,
        [.. (r?.Warnings ?? []).Select(x => new MaintenanceWarningDto(x.Code, x.Subject))]);

    private static string AdviceName(UpdateAdvice advice) => advice switch
    {
        UpdateAdvice.NotInstalled => "not_installed",
        UpdateAdvice.UpToDate => "up_to_date",
        UpdateAdvice.UpdateAvailable => "update_available",
        _ => "unknown",
    };

    private static string DiskName(DiskVolume disk) => disk switch
    {
        DiskVolume.Data => "data",
        DiskVolume.Database => "database",
        _ => "shared",
    };
}
