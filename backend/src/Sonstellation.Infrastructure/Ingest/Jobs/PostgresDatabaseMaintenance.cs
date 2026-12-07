using System.Diagnostics;
using Npgsql;
using Sonstellation.Application.Ops;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Ops;

namespace Sonstellation.Infrastructure.Ingest.Jobs;

/// <summary>
/// The <c>maintenance</c> job (slice 4.4, D-54, rule maintenance-v2), at the end of every setup or update chain and on an administrator's request.
/// Only schema <c>catalog</c>, in three steps:
/// <list type="number">
/// <item><b>leftovers</b>: invalid <c>…_ccnew</c> / <c>…_ccold</c> indexes left by a failed <c>REINDEX CONCURRENTLY</c> are dropped
/// (<c>DROP INDEX CONCURRENTLY</c>) — on every attempt, also a resumed one, because the attempt before may have died in a rebuild. A valid
/// index of such a name is reported as a warning and neither dropped nor rebuilt;</item>
/// <item><b>vacuum</b>: <c>VACUUM (ANALYZE)</c> of every catalogue table. Imports update and delete rows in place, which leaves dead row versions;
/// VACUUM makes their space reusable and marks pages all-visible (index-only scans), ANALYZE gives the planner and the bloat estimate fresh
/// statistics. Tables an import did not touch cost little: VACUUM skips all-visible pages and ANALYZE reads a sample. Plain VACUUM never blocks
/// reads or writes; VACUUM FULL (which would) is never used;</item>
/// <item><b>reindex</b>: a statistics-based estimate of every valid B-tree index (no index is read); an index at or above the threshold is rebuilt
/// with <c>REINDEX INDEX CONCURRENTLY</c> (reads and writes go on) when the database disk has the room rule reindex-space-v1 asks for, else it
/// is skipped and named in the report. The free space is read from <c>Worker__DatabaseDiskPath</c> only: without it nothing is rebuilt (the
/// data folder's disk says nothing about the database's). A rebuild that fails has its half-built copy dropped at once, and the run goes on.</item>
/// </list>
/// Names reach SQL only as identifiers quoted by PostgreSQL (<c>format('%I.%I')</c>) from the system catalogue. None of these commands runs in a
/// transaction (PostgreSQL forbids it), so each one is its own; a cancelled rebuild leaves an invalid index that the next attempt drops.
/// </summary>
public sealed class PostgresDatabaseMaintenance(NpgsqlDataSource dataSource, WorkerOptions options, IDiskSpace disk, ReindexThreshold? threshold = null)
    : IDatabaseMaintenance
{
    private readonly ReindexThreshold _threshold = threshold ?? ReindexThreshold.Default;

    /// <summary>
    /// The statistics-based B-tree bloat estimate (after the well-known check_postgres / ioguix "btree bloat" query, BSD-licensed; rewritten).
    /// Per index: the expected leaf-tuple width from <c>pg_stats</c> (average width and null fraction of each key and INCLUDE column, an
    /// expression column's statistics under the index's own name), aligned to 8 bytes (64-bit builds), plus a 4-byte line pointer; the pages
    /// that many tuples need at the index's fill factor (default 90) after the page header (24) and the B-tree special space (16); the waste is
    /// the pages beyond that. An index without statistics for every column, or never vacuumed (<c>reltuples</c> &lt; 0), gets no estimate:
    /// it is never rebuilt on a guess.
    /// </summary>
    internal const string BloatEstimateSql = """
        WITH idx AS (
            SELECT n.nspname, ct.relname AS tblname, ci.relname AS idxname, ci.oid AS idxoid, i.indrelid AS tbloid, ci.reltuples, ci.relpages,
                   i.indnatts, coalesce(substring(array_to_string(ci.reloptions, ' ') FROM 'fillfactor=([0-9]+)')::int, 90) AS fillfactor,
                   string_to_array(textin(int2vectorout(i.indkey)), ' ')::int[] AS indkey, format('%I.%I', n.nspname, ci.relname) AS qualified
            FROM pg_index i
            JOIN pg_class ci ON ci.oid = i.indexrelid
            JOIN pg_class ct ON ct.oid = i.indrelid
            JOIN pg_namespace n ON n.oid = ci.relnamespace
            WHERE n.nspname = @schema AND ci.relam = (SELECT oid FROM pg_am WHERE amname = 'btree') AND i.indisvalid AND i.indisready
              AND ci.relpages > 0 AND ci.reltuples >= 0),
        cols AS (
            SELECT idx.qualified, idx.idxname, idx.idxoid, idx.nspname, idx.reltuples, idx.relpages, idx.fillfactor,
                   CASE WHEN idx.indkey[a.pos] <> 0 THEN idx.tblname ELSE idx.idxname END AS statrel, coalesce(ta.attname, ia.attname) AS attname
            FROM idx
            CROSS JOIN LATERAL generate_series(1, idx.indnatts) AS a(pos)
            LEFT JOIN pg_attribute ta ON idx.indkey[a.pos] <> 0 AND ta.attrelid = idx.tbloid AND ta.attnum = idx.indkey[a.pos]
            LEFT JOIN pg_attribute ia ON idx.indkey[a.pos] = 0 AND ia.attrelid = idx.idxoid AND ia.attnum = a.pos),
        widths AS (
            SELECT c.qualified, c.idxname, c.idxoid, c.reltuples, c.relpages, c.fillfactor, count(*) AS columns, count(s.attname) AS with_stats,
                   CASE WHEN max(coalesce(s.null_frac, 0)) = 0 THEN 8 ELSE 8 + ((32 + 8 - 1) / 8) END AS header,
                   sum((1 - coalesce(s.null_frac, 0)) * coalesce(s.avg_width, 1024)) AS data_width
            FROM cols c
            LEFT JOIN pg_stats s ON s.schemaname = c.nspname AND s.tablename = c.statrel AND s.attname = c.attname
            GROUP BY c.qualified, c.idxname, c.idxoid, c.reltuples, c.relpages, c.fillfactor),
        estimate AS (
            SELECT w.*, current_setting('block_size')::numeric AS bs,
                   1 + ceil(w.reltuples / floor((current_setting('block_size')::numeric - 24 - 16) * w.fillfactor
                                                / (100 * (4 + 8 * ceil(w.header / 8.0) + 8 * ceil(w.data_width / 8.0))))) AS expected_pages
            FROM widths w WHERE w.with_stats = w.columns)
        SELECT qualified, idxname, pg_relation_size(idxoid) AS bytes, greatest(0, (relpages - expected_pages) * bs)::bigint AS bloat_bytes
        FROM estimate ORDER BY qualified
        """;

    public async Task RunAsync(IJobLease lease, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        var clock = Stopwatch.StartNew();
        var done = lease.Job.CompletedSteps.ToHashSet(StringComparer.Ordinal);
        // A resumed run carries on with what the earlier attempt reported (every step can run again safely).
        var earlier = MaintenanceReport.FromJson(lease.Job.Result);
        var sizeBefore = earlier?.DatabaseBytesBefore ?? await DatabaseBytesAsync(cancellationToken).ConfigureAwait(false);
        var report = (earlier ?? new MaintenanceReport(MaintenanceRules.Version, _threshold.Percent, _threshold.MinBytes, [], 0, 0, [], [], 0, sizeBefore, null))
            with
        { Rule = MaintenanceRules.Version, Warnings = [] };
        var spent = earlier?.DurationMilliseconds ?? 0;
        var warnings = new List<MaintenanceWarning>();

        // Every stored result carries the time of all attempts so far, so an attempt that dies still counts.
        async Task SaveAsync()
        {
            report = report with { DurationMilliseconds = spent + clock.ElapsedMilliseconds, Warnings = [.. warnings] };
            await lease.SetResultAsync(report.ToJson(), cancellationToken).ConfigureAwait(false);
        }

        // Leftovers on every attempt, also a resumed one: the attempt before may have died in the middle of a rebuild.
        await lease.ReportAsync(new JobProgress("leftovers"), cancellationToken).ConfigureAwait(false);
        var (dropped, suspects) = await DropLeftoversAsync(lease, cancellationToken).ConfigureAwait(false);
        report = report with { DroppedLeftovers = [.. report.DroppedLeftovers, .. dropped] };
        foreach (var suspect in suspects)
        {
            warnings.Add(new MaintenanceWarning(MaintenanceWarningCodes.SuspectIndexName, suspect));
            await lease.LogAsync(JobLogLevel.Warning,
                $"{suspect} is a valid index named like the copy of an interrupted rebuild: left alone, never rebuilt. Check it by hand.", cancellationToken)
                .ConfigureAwait(false);
        }

        await SaveAsync().ConfigureAwait(false);
        if (!done.Contains("leftovers")) await lease.StepDoneAsync("leftovers", cancellationToken).ConfigureAwait(false);

        if (!done.Contains("vacuum"))
        {
            var tables = await NamesAsync("""
                SELECT format('%I.%I', n.nspname, c.relname) FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
                WHERE n.nspname = @schema AND c.relkind IN ('r', 'm') ORDER BY c.relname
                """, cancellationToken).ConfigureAwait(false);
            for (var i = 0; i < tables.Count; i++)
            {
                await lease.ReportAsync(new JobProgress("vacuum:" + tables[i], i, tables.Count), cancellationToken).ConfigureAwait(false);
                await ExecuteAsync($"VACUUM (ANALYZE) {tables[i]}", cancellationToken).ConfigureAwait(false);
            }

            report = report with { TablesVacuumed = tables.Count };
            await lease.LogAsync(JobLogLevel.Info, $"VACUUM (ANALYZE) of {tables.Count} catalogue tables.", cancellationToken).ConfigureAwait(false);
            await SaveAsync().ConfigureAwait(false);
            await lease.StepDoneAsync("vacuum", cancellationToken).ConfigureAwait(false);
        }

        await lease.ReportAsync(new JobProgress("estimate"), cancellationToken).ConfigureAwait(false);
        var estimates = await EstimateBloatAsync(cancellationToken).ConfigureAwait(false);
        // A valid index named like a rebuild copy is not ours to judge (rule maintenance-v2): reported above, never rebuilt.
        var due = estimates.Where(e => !MaintenanceRules.IsSuspectName(e.Name, valid: true)
                                       && MaintenanceRules.NeedsReindex(e.Bytes, e.BloatBytes, _threshold)).ToList();
        await lease.LogAsync(JobLogLevel.Info,
            $"Bloat estimated for {estimates.Count} indexes; {due.Count} at or above {_threshold.Percent} % and {DataPaths.Gib(_threshold.MinBytes)} GiB.",
            cancellationToken).ConfigureAwait(false);
        var rebuilt = new List<RebuiltIndex>(report.Rebuilt);
        var skipped = new List<SkippedIndex>();
        var databaseDisk = options.DatabaseDiskPath;
        if (databaseDisk is null && due.Count > 0)
        {
            // Rule reindex-space-v1: the data folder's free space says nothing about the database's disk, so nothing is rebuilt on it.
            skipped.AddRange(due.Select(d => new SkippedIndex(d.Qualified, d.Bytes, d.BloatBytes, MaintenanceWarningCodes.DatabaseDiskUnknown)));
            warnings.Add(new MaintenanceWarning(MaintenanceWarningCodes.DatabaseDiskUnknown, null));
            await lease.LogAsync(JobLogLevel.Warning,
                $"Worker__DatabaseDiskPath is not set: the free space of the database's disk is not known, so {due.Count} bloated indexes were not rebuilt "
                + $"({ReindexSpace.Version}).", cancellationToken).ConfigureAwait(false);
            due = [];
        }

        var maxWal = due.Count == 0 ? 0 : await MaxWalBytesAsync(cancellationToken).ConfigureAwait(false);
        for (var i = 0; i < due.Count; i++)
        {
            var index = due[i];
            await lease.ReportAsync(new JobProgress("reindex:" + index.Qualified, i, due.Count), cancellationToken).ConfigureAwait(false);
            var required = ReindexSpace.Required(index.Bytes, maxWal, disk.TotalBytes(databaseDisk!));
            var free = disk.FreeBytes(databaseDisk!);
            if (!ReindexSpace.Allows(free, required))
            {
                skipped.Add(new SkippedIndex(index.Qualified, index.Bytes, index.BloatBytes, JobErrorCodes.DiskSpace));
                await lease.LogAsync(JobLogLevel.Warning,
                    $"{index.Qualified} not rebuilt: {DataPaths.Gib(required)} GiB needed on the database disk ({ReindexSpace.Version}: twice the index, "
                    + $"max_wal_size and a reserve), {DataPaths.Gib(free)} GiB free.", cancellationToken).ConfigureAwait(false);
                continue;
            }

            try
            {
                await ExecuteAsync($"REINDEX INDEX CONCURRENTLY {index.Qualified}", cancellationToken).ConfigureAwait(false);
            }
            catch (PostgresException failed)
            {
                // The half-built copy is invalid but still costs every write; drop it now, not at the next run. The old index stays in use.
                var copies = await DropLeftoversOfAsync(index.Name, cancellationToken).ConfigureAwait(false);
                report = report with { DroppedLeftovers = [.. report.DroppedLeftovers, .. copies] };
                skipped.Add(new SkippedIndex(index.Qualified, index.Bytes, index.BloatBytes, MaintenanceWarningCodes.RebuildFailed));
                warnings.Add(new MaintenanceWarning(MaintenanceWarningCodes.RebuildFailed, index.Qualified));
                await lease.LogAsync(JobLogLevel.Warning,
                    $"{index.Qualified} could not be rebuilt ({failed.SqlState}); its half-built copy {(copies.Count == 0 ? "(none found)" : string.Join(", ", copies))} "
                    + "was dropped and the old index is still in use.", cancellationToken).ConfigureAwait(false);
                report = report with { Skipped = [.. skipped] };
                await SaveAsync().ConfigureAwait(false);
                continue;
            }

            var after = await IndexBytesAsync(index.Name, cancellationToken).ConfigureAwait(false);
            rebuilt.Add(new RebuiltIndex(index.Qualified, index.Bytes, after, index.BloatBytes));
            await lease.LogAsync(JobLogLevel.Info,
                $"{index.Qualified} rebuilt: {DataPaths.Gib(index.Bytes)} → {DataPaths.Gib(after)} GiB (estimated bloat {DataPaths.Gib(index.BloatBytes)} GiB).",
                cancellationToken).ConfigureAwait(false);
            report = report with { Rebuilt = [.. rebuilt] };
            await SaveAsync().ConfigureAwait(false);
        }

        report = report with
        {
            IndexesEstimated = estimates.Count,
            Rebuilt = [.. rebuilt],
            Skipped = [.. skipped],
            DatabaseBytesAfter = await DatabaseBytesAsync(cancellationToken).ConfigureAwait(false),
        };
        await SaveAsync().ConfigureAwait(false);
        await lease.ReportAsync(new JobProgress("done", due.Count, due.Count), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The statistics-based estimate for every valid B-tree index of the catalogue (used by the job and its tests).</summary>
    internal async Task<IReadOnlyList<BloatEstimate>> EstimateBloatAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(BloatEstimateSql);
        command.Parameters.AddWithValue("schema", MaintenanceRules.Schema);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var list = new List<BloatEstimate>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            list.Add(new BloatEstimate(reader.GetString(0), reader.GetString(1), reader.GetInt64(2), reader.GetInt64(3)));
        }

        return list;
    }

    /// <summary>Drops every invalid rebuild copy in the catalogue; returns what it dropped and the valid indexes that carry such a name.</summary>
    private async Task<(IReadOnlyList<string> Dropped, IReadOnlyList<string> Suspects)> DropLeftoversAsync(IJobLease lease, CancellationToken cancellationToken)
    {
        var candidates = await RebuildCopiesAsync(null, cancellationToken).ConfigureAwait(false);
        var dropped = new List<string>();
        foreach (var (qualified, _, _) in candidates.Where(c => MaintenanceRules.IsLeftover(c.Name, c.Valid)))
        {
            await lease.LogAsync(JobLogLevel.Warning, $"Dropping {qualified}: an invalid index left by an interrupted rebuild.", cancellationToken)
                .ConfigureAwait(false);
            await ExecuteAsync($"DROP INDEX CONCURRENTLY IF EXISTS {qualified}", cancellationToken).ConfigureAwait(false);
            dropped.Add(qualified);
        }

        return (dropped, [.. candidates.Where(c => MaintenanceRules.IsSuspectName(c.Name, c.Valid)).Select(c => c.Qualified)]);
    }

    /// <summary>Drops the invalid copies a failed rebuild of <paramref name="indexName"/> left on that index's own table.</summary>
    private async Task<IReadOnlyList<string>> DropLeftoversOfAsync(string indexName, CancellationToken cancellationToken)
    {
        var dropped = new List<string>();
        foreach (var (qualified, name, valid) in await RebuildCopiesAsync(indexName, cancellationToken).ConfigureAwait(false))
        {
            if (!MaintenanceRules.IsLeftover(name, valid)) continue;
            await ExecuteAsync($"DROP INDEX CONCURRENTLY IF EXISTS {qualified}", cancellationToken).ConfigureAwait(false);
            dropped.Add(qualified);
        }

        return dropped;
    }

    /// <summary>
    /// The catalogue's indexes named like a rebuild copy; with <paramref name="ofIndex"/>, only the copies of that index: on the same table and
    /// named after it (<c>{index}_ccnew</c>, <c>{index}_ccnew1</c>, …; PostgreSQL shortens the base name to fit 63 bytes).
    /// </summary>
    private async Task<List<(string Qualified, string Name, bool Valid)>> RebuildCopiesAsync(string? ofIndex, CancellationToken cancellationToken)
    {
        var candidates = new List<(string Qualified, string Name, bool Valid)>();
        await using var command = dataSource.CreateCommand("""
            SELECT format('%I.%I', n.nspname, c.relname), c.relname, i.indisvalid
            FROM pg_index i JOIN pg_class c ON c.oid = i.indexrelid JOIN pg_namespace n ON n.oid = c.relnamespace
            WHERE n.nspname = @schema AND c.relname ~ '_cc(new|old)[0-9]*$'
              AND (@of::text IS NULL OR i.indrelid = (
                    SELECT o.indrelid FROM pg_index o JOIN pg_class oc ON oc.oid = o.indexrelid
                    WHERE oc.relnamespace = n.oid AND oc.relname = @of)
                   AND starts_with(c.relname, left(@of, length(regexp_replace(c.relname, '_cc(new|old)[0-9]*$', '')))))
            ORDER BY c.relname
            """);
        command.Parameters.AddWithValue("schema", MaintenanceRules.Schema);
        command.Parameters.Add(new NpgsqlParameter("of", NpgsqlTypes.NpgsqlDbType.Text) { Value = (object?)ofIndex ?? DBNull.Value });
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false)) candidates.Add((reader.GetString(0), reader.GetString(1), reader.GetBoolean(2)));
        return candidates;
    }

    private async Task<long> MaxWalBytesAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("SELECT pg_size_bytes(setting || unit) FROM pg_settings WHERE name = 'max_wal_size'");
        return (long)(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
    }

    private async Task<IReadOnlyList<string>> NamesAsync(string sql, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(sql);
        command.Parameters.AddWithValue("schema", MaintenanceRules.Schema);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var names = new List<string>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false)) names.Add(reader.GetString(0));
        return names;
    }

    private async Task<long> IndexBytesAsync(string name, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("""
            SELECT pg_relation_size(c.oid) FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace WHERE n.nspname = @schema AND c.relname = @name
            """);
        command.Parameters.AddWithValue("schema", MaintenanceRules.Schema);
        command.Parameters.AddWithValue("name", name);
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is long bytes ? bytes : 0;
    }

    private async Task<long> DatabaseBytesAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("SELECT pg_database_size(current_database())");
        return (long)(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
    }

    /// <summary>
    /// One maintenance command, outside any transaction and without a time limit (a rebuild of a large index takes minutes). Only ever called
    /// with a fixed command word and an identifier PostgreSQL quoted itself.
    /// </summary>
    private async Task ExecuteAsync(string sql, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(sql);
        command.CommandTimeout = 0;
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>One index's estimate: its schema-qualified, quoted name; its plain name; its size; the estimated waste in bytes.</summary>
internal sealed record BloatEstimate(string Qualified, string Name, long Bytes, long BloatBytes);
