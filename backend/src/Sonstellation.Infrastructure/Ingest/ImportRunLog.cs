using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Catalog;
using Sonstellation.Infrastructure.Persistence;

namespace Sonstellation.Infrastructure.Ingest;

/// <summary>
/// Kit rule 17 / ADR 0014 §4: the ImportRun state machine. Every transition is checked against <see cref="ImportRunStates.CanMove"/> and
/// recorded (when, from → to, actor, stage, detail) before the run's state changes.
/// </summary>
internal sealed partial class ImportRunLog(CatalogDbContext db, TimeProvider time, IIdGenerator ids, ILogger<ImportRunLog> logger)
{
    public const string Actor = "Sonstellation (ingest)";

    public async Task<Guid> RequestAsync(string source, string sourceVersion, string pipelineVersion, CancellationToken cancellationToken)
    {
        var run = new ImportRunRow
        {
            Id = ids.NewId(),
            Source = source,
            SourceVersion = sourceVersion,
            PipelineVersion = pipelineVersion,
            State = nameof(ImportRunState.Requested),
            RequestedAt = time.GetUtcNow(),
        };
        db.ImportRuns.Add(run);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        LogRequested(logger, run.Id, source, sourceVersion);
        return run.Id;
    }

    public async Task MoveAsync(Guid runId, ImportRunState to, string? stage, string? detail, object? counts, CancellationToken cancellationToken)
    {
        var run = await db.ImportRuns.SingleAsync(r => r.Id == runId, cancellationToken).ConfigureAwait(false);
        var from = Enum.Parse<ImportRunState>(run.State);
        if (!ImportRunStates.CanMove(from, to))
        {
            throw new InvalidOperationException($"Import run {runId}: {from} → {to} is not an allowed transition.");
        }

        var now = time.GetUtcNow();
        db.ImportRunTransitions.Add(new ImportRunTransitionRow
        {
            ImportRunId = runId,
            At = now,
            FromState = from.ToString(),
            ToState = to.ToString(),
            Actor = Actor,
            Stage = stage,
            Detail = detail,
        });
        run.State = to.ToString();
        run.Stage = stage;
        if (to is ImportRunState.Completed or ImportRunState.Failed) run.FinishedAt = now;
        if (to is ImportRunState.Failed) run.Error = detail;
        if (counts is not null) run.Counts = JsonSerializer.Serialize(counts);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        LogMoved(logger, runId, from, to, stage);
    }

    /// <summary>Records the stage the run is in (no state change).</summary>
    public async Task StageAsync(Guid runId, string stage, CancellationToken cancellationToken)
    {
        await db.ImportRuns.Where(r => r.Id == runId)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.Stage, stage), cancellationToken).ConfigureAwait(false);
        LogStage(logger, runId, stage);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Import run {RunId} requested: {Source} {SourceVersion}")]
    private static partial void LogRequested(ILogger logger, Guid runId, string source, string sourceVersion);

    [LoggerMessage(Level = LogLevel.Information, Message = "Import run {RunId}: {From} → {To} (stage {Stage})")]
    private static partial void LogMoved(ILogger logger, Guid runId, ImportRunState from, ImportRunState to, string? stage);

    [LoggerMessage(Level = LogLevel.Information, Message = "Import run {RunId}: stage {Stage}")]
    private static partial void LogStage(ILogger logger, Guid runId, string stage);
}
