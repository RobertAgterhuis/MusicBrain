using Npgsql;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Ops;

namespace Sonstellation.Infrastructure.Ops;

/// <summary>
/// Slices 4.3 and 4.4: the source and disk status the worker writes and the admin screen reads (<c>ops.source_status</c>, <c>ops.disk_probe</c>),
/// what the catalogue holds per source (<c>ingest.import_run</c>, read only) and the database's size.
/// </summary>
public sealed class PostgresOpsStatusStore(NpgsqlDataSource dataSource) : IOpsStatusStore
{
    public async Task SaveSourceCheckAsync(SourceCheck check, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(check);
        if (check.Source == DataSource.Wikimedia) throw new ArgumentException("Wikimedia publishes no versioned dump to check.", nameof(check));
        // A failed check keeps the last good answer: the screen shows it with the error instead of forgetting what it knew.
        await using var command = dataSource.CreateCommand("""
            INSERT INTO ops.source_status AS s (source, available_version, available_bytes, available_seen_at, checked_at, error_code)
            VALUES (@source, @version, @bytes, @seen, @checked, @error)
            ON CONFLICT (source) DO UPDATE SET
                available_version = CASE WHEN EXCLUDED.error_code IS NULL THEN EXCLUDED.available_version ELSE s.available_version END,
                available_bytes = CASE WHEN EXCLUDED.error_code IS NULL THEN EXCLUDED.available_bytes ELSE s.available_bytes END,
                available_seen_at = CASE WHEN EXCLUDED.error_code IS NULL THEN EXCLUDED.available_seen_at ELSE s.available_seen_at END,
                checked_at = EXCLUDED.checked_at,
                error_code = EXCLUDED.error_code
            """);
        command.Parameters.AddWithValue("source", check.Source.Name());
        command.Parameters.AddWithValue("version", (object?)check.AvailableVersion ?? DBNull.Value);
        command.Parameters.AddWithValue("bytes", (object?)check.AvailableBytes ?? DBNull.Value);
        command.Parameters.AddWithValue("seen", (object?)check.AvailableSeenAt ?? DBNull.Value);
        command.Parameters.AddWithValue("checked", check.CheckedAt);
        command.Parameters.AddWithValue("error", (object?)check.ErrorCode ?? DBNull.Value);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<SourceCheck>> GetSourceChecksAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("""
            SELECT source, available_version, available_bytes, available_seen_at, checked_at, error_code FROM ops.source_status ORDER BY source
            """);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var list = new List<SourceCheck>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            list.Add(new SourceCheck(OpsWireNames.ParseSource(reader.GetString(0)), reader.IsDBNull(1) ? null : reader.GetString(1),
                reader.IsDBNull(2) ? null : reader.GetInt64(2), reader.IsDBNull(3) ? null : reader.GetFieldValue<DateTimeOffset>(3),
                reader.GetFieldValue<DateTimeOffset>(4), reader.IsDBNull(5) ? null : reader.GetString(5)));
        }

        return list;
    }

    public async Task<IReadOnlyList<InstalledRelease>> GetInstalledAsync(CancellationToken cancellationToken)
    {
        // The pipelines name their source MusicBrainz / Wikimedia / Discogs (ADR 0014); a source the worker does not know is ignored.
        await using var command = dataSource.CreateCommand("""
            SELECT DISTINCT ON (source) source, source_version, finished_at FROM ingest.import_run
            WHERE state = 'Completed' AND finished_at IS NOT NULL
            ORDER BY source, finished_at DESC, id DESC
            """);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var list = new List<InstalledRelease>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            if (!Enum.TryParse<DataSource>(reader.GetString(0), ignoreCase: false, out var source) || !Enum.IsDefined(source)) continue;
            list.Add(new InstalledRelease(source, reader.GetString(1), reader.GetFieldValue<DateTimeOffset>(2)));
        }

        return list;
    }

    public async Task SaveDiskProbeAsync(DiskProbe probe, string workerId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(probe);
        ArgumentException.ThrowIfNullOrWhiteSpace(workerId);
        await using var command = dataSource.CreateCommand("""
            INSERT INTO ops.disk_probe AS p (id, probed_at, worker_id, data_free_bytes, data_total_bytes, database_free_bytes, database_total_bytes,
                                              shared, virtual_disk)
            VALUES (1, @at, @worker, @dataFree, @dataTotal, @dbFree, @dbTotal, @shared, @virtual)
            ON CONFLICT (id) DO UPDATE SET probed_at = EXCLUDED.probed_at, worker_id = EXCLUDED.worker_id, data_free_bytes = EXCLUDED.data_free_bytes,
                data_total_bytes = EXCLUDED.data_total_bytes, database_free_bytes = EXCLUDED.database_free_bytes,
                database_total_bytes = EXCLUDED.database_total_bytes, shared = EXCLUDED.shared, virtual_disk = EXCLUDED.virtual_disk
            """);
        command.Parameters.AddWithValue("at", probe.ProbedAt);
        command.Parameters.AddWithValue("worker", workerId.Length > 100 ? workerId[..100] : workerId);
        command.Parameters.AddWithValue("dataFree", Math.Max(0, probe.DataFreeBytes));
        command.Parameters.AddWithValue("dataTotal", (object?)NonNegative(probe.DataTotalBytes) ?? DBNull.Value);
        command.Parameters.AddWithValue("dbFree", (object?)NonNegative(probe.DatabaseFreeBytes) ?? DBNull.Value);
        command.Parameters.AddWithValue("dbTotal", (object?)NonNegative(probe.DatabaseTotalBytes) ?? DBNull.Value);
        command.Parameters.AddWithValue("shared", probe.Shared);
        command.Parameters.AddWithValue("virtual", probe.VirtualDisk);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<DiskProbe?> GetDiskProbeAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("""
            SELECT probed_at, data_free_bytes, data_total_bytes, database_free_bytes, database_total_bytes, shared, virtual_disk
            FROM ops.disk_probe WHERE id = 1
            """);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false)) return null;
        return new DiskProbe(reader.GetFieldValue<DateTimeOffset>(0), reader.GetInt64(1), reader.IsDBNull(2) ? null : reader.GetInt64(2),
            reader.IsDBNull(3) ? null : reader.GetInt64(3), reader.IsDBNull(4) ? null : reader.GetInt64(4), reader.GetBoolean(5), reader.GetBoolean(6));
    }

    public async Task<long> GetDatabaseBytesAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("SELECT pg_database_size(current_database())");
        return (long)(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
    }

    private static long? NonNegative(long? value) => value is { } v ? Math.Max(0, v) : null;
}
