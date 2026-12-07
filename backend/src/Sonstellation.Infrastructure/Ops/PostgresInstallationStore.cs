using Npgsql;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Ops;

namespace Sonstellation.Infrastructure.Ops;

/// <summary>
/// The one row of <c>ops.installation</c> (ADR 0018 §2). Every move is a guarded UPDATE (forward only, rule installation-v2) and the table's
/// trigger refuses a move backwards for every role, so two callers racing each other can only both move it forward. Adoption is one SQL
/// function, shared with the migration that introduced it.
/// </summary>
public sealed class PostgresInstallationStore(NpgsqlDataSource dataSource) : IInstallationStore
{
    public async Task<InstallationState> GetAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("SELECT phase, completed_at, adopted FROM ops.installation WHERE id = 1");
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException("ops.installation has no row: apply the ops migrations (Sonstellation.Ingest migrate).");
        }

        return new InstallationState(ParsePhase(reader.GetString(0)), reader.IsDBNull(1) ? null : reader.GetFieldValue<DateTimeOffset>(1),
            reader.GetBoolean(2));
    }

    public Task MarkInProgressAsync(CancellationToken cancellationToken) =>
        ExecuteAsync("UPDATE ops.installation SET phase = 'in_progress', updated_at = now() WHERE id = 1 AND phase = 'not_started'", cancellationToken);

    public Task CompleteAsync(CancellationToken cancellationToken) => ExecuteAsync(
        "UPDATE ops.installation SET phase = 'completed', completed_at = now(), updated_at = now() WHERE id = 1 AND phase <> 'completed'",
        cancellationToken);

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

    private async Task ExecuteAsync(string sql, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(sql);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }
}
