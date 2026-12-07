using Npgsql;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Admin;
using Sonstellation.Domain.Ops;

namespace Sonstellation.Infrastructure.Ops;

/// <summary>
/// The one row of <c>ops.installation</c> (ADR 0018 §2). Every move is a guarded UPDATE (forward only, rule installation-v2) and the table's
/// trigger refuses a move backwards for every role, so two callers racing each other can only both move it forward. Adoption is one SQL
/// function, shared with the migration that introduced it. Changes made during setup and the completion of setup exclude each other through
/// one advisory lock (ADR 0018 "Review of 4.2", S-L3): a change holds it shared for as long as it runs, the completion takes it exclusively,
/// so no write that began while setup was open lands after it closed, and what "ready" saw is still true when the phase moves.
/// </summary>
public sealed class PostgresInstallationStore(NpgsqlDataSource dataSource) : IInstallationStore
{
    /// <summary>Advisory lock key of the setup gate ("OPSSETUP" cut to 48 bits, in the style of the queue's enqueue lock).</summary>
    private const long SetupGate = 0x4F50_5353_4554;

    public async Task<InstallationState> GetAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("SELECT phase, completed_at, adopted, admin_created_at FROM ops.installation WHERE id = 1");
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException("ops.installation has no row: apply the ops migrations (Sonstellation.Ingest migrate).");
        }

        return new InstallationState(ParsePhase(reader.GetString(0)), reader.IsDBNull(1) ? null : reader.GetFieldValue<DateTimeOffset>(1),
            reader.GetBoolean(2), reader.IsDBNull(3) ? null : reader.GetFieldValue<DateTimeOffset>(3));
    }

    public async Task<bool> WhileOpenAsync(Func<CancellationToken, Task> change, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(change);
        // The lock lives in this transaction; the change itself works on its own connections (stores, the queue) and is done before the
        // transaction ends, which is what keeps a completion waiting.
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var tx = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        if (await LockedPhaseAsync(connection, tx, SharedGate, cancellationToken).ConfigureAwait(false) == InstallationPhase.Completed)
        {
            return false;
        }

        await change(cancellationToken).ConfigureAwait(false);
        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    public Task MarkInProgressAsync(CancellationToken cancellationToken) =>
        ExecuteAsync("UPDATE ops.installation SET phase = 'in_progress', updated_at = now() WHERE id = 1 AND phase = 'not_started'", cancellationToken);

    public async Task<bool> CompleteAsync(Func<CancellationToken, Task<bool>> ready, AuditEntry audit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ready);
        ArgumentNullException.ThrowIfNull(audit);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var tx = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        if (await LockedPhaseAsync(connection, tx, ExclusiveGate, cancellationToken).ConfigureAwait(false) == InstallationPhase.Completed)
        {
            return true;
        }

        if (!await ready(cancellationToken).ConfigureAwait(false)) return false;
        await using (var complete = new NpgsqlCommand(
            "UPDATE ops.installation SET phase = 'completed', completed_at = now(), updated_at = now() WHERE id = 1 AND phase <> 'completed'", connection, tx))
        {
            await complete.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await PostgresJobQueue.InsertAuditAsync(connection, tx, audit, cancellationToken).ConfigureAwait(false);
        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    public Task RecordAdminCreatedAsync(CancellationToken cancellationToken) => ExecuteAsync(
        "UPDATE ops.installation SET admin_created_at = now(), updated_at = now() WHERE id = 1 AND admin_created_at IS NULL", cancellationToken);

    public async Task<bool> AdoptIfImportedAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("SELECT ops.adopt_existing_installation()");
        return (bool)(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
    }

    public async Task<bool> CatalogueImportedAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            "SELECT EXISTS (SELECT 1 FROM ingest.import_run WHERE source = 'MusicBrainz' AND state = 'Completed')");
        return (bool)(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
    }

    internal static InstallationPhase ParsePhase(string name) => name switch
    {
        "not_started" => InstallationPhase.NotStarted,
        "in_progress" => InstallationPhase.InProgress,
        "completed" => InstallationPhase.Completed,
        _ => throw new InvalidOperationException($"Unknown installation phase '{name}'."),
    };

    private const string SharedGate = "SELECT pg_advisory_xact_lock_shared(@key)";
    private const string ExclusiveGate = "SELECT pg_advisory_xact_lock(@key)";

    /// <summary>Takes the setup gate (<see cref="SharedGate"/> or <see cref="ExclusiveGate"/>) and reads the phase under it.</summary>
    private static async Task<InstallationPhase> LockedPhaseAsync(
        NpgsqlConnection connection, NpgsqlTransaction tx, string gateSql, CancellationToken cancellationToken)
    {
        await using (var gate = new NpgsqlCommand(gateSql, connection, tx))
        {
            gate.Parameters.AddWithValue("key", SetupGate);
            await gate.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await using var phase = new NpgsqlCommand("SELECT phase FROM ops.installation WHERE id = 1", connection, tx);
        return ParsePhase((string)(await phase.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException("ops.installation has no row: apply the ops migrations (Sonstellation.Ingest migrate).")));
    }

    private async Task ExecuteAsync(string sql, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(sql);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }
}
