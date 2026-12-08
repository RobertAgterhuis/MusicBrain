using Npgsql;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Access;
using Sonstellation.Domain.Admin;
using Sonstellation.Domain.Personal;
using Sonstellation.Infrastructure.Ops;

namespace Sonstellation.Infrastructure.Access;

/// <summary>
/// The user list in schema <c>access</c> (D-60, ADR 0021). Plain SQL on the shared data source, so the API and the worker use the same
/// adapter. Every change of an entry runs in one transaction under one advisory lock — the count of "other active administrators" a guard
/// decides on cannot change under it — and writes its audit row in that transaction. The database keeps the same two promises by itself
/// (trigger <c>access.user_entry_guard</c>): an identity, once bound, never changes, and the last active administrator stays.
/// </summary>
public sealed class PostgresAccessStore(NpgsqlDataSource dataSource) : IAccessStore
{
    /// <summary>The advisory lock of the user list; the trigger takes the same one.</summary>
    public const long ListLock = 6003102999331947347; // 0x534F4E5F41434353, "SON_ACCS"; the same number is in migration UserList

    /// <summary>SQLSTATE the trigger raises when a change would leave no active administrator.</summary>
    public const string LastAdministratorState = "SN409";

    private const string Columns = "id, email, status, role, issuer, subject, account, account_error, invited_by, created_at, activated_at";

    public async Task<UserEntry?> FindForCallerAsync(OidcIdentity identity, bool includeUnboundSubject, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(identity);
        await using var command = dataSource.CreateCommand($"""
            SELECT {Columns} FROM access.user_entry
            WHERE (issuer = @issuer AND subject = @subject) OR (@unbound AND issuer IS NULL AND status = 'invited' AND subject = @subject)
            ORDER BY issuer IS NULL
            LIMIT 1
            """);
        command.Parameters.AddWithValue("issuer", identity.Issuer);
        command.Parameters.AddWithValue("subject", identity.Subject);
        command.Parameters.AddWithValue("unbound", includeUnboundSubject);
        return await ReadOneAsync(command, cancellationToken).ConfigureAwait(false);
    }

    public Task<UserEntry?> ActivateBySubjectAsync(OidcIdentity identity, DateTimeOffset at, AuditEntry audit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(identity);
        return BindAsync($"""
            UPDATE access.user_entry SET status = 'active', issuer = @issuer, activated_at = @at
            WHERE issuer IS NULL AND status = 'invited' AND subject = @subject
              AND NOT EXISTS (SELECT 1 FROM access.user_entry bound WHERE bound.issuer = @issuer AND bound.subject = @subject)
            RETURNING {Columns}
            """, null, identity, at, audit, cancellationToken);
    }

    public Task<UserEntry?> BindByAddressAsync(string address, OidcIdentity identity, DateTimeOffset at, AuditEntry audit, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(address);
        ArgumentNullException.ThrowIfNull(identity);
        return BindAsync($"""
            UPDATE access.user_entry SET status = 'active', issuer = @issuer, subject = @subject, activated_at = @at
            WHERE issuer IS NULL AND subject IS NULL AND status = 'invited' AND email = @email
              AND NOT EXISTS (SELECT 1 FROM access.user_entry bound WHERE bound.issuer = @issuer AND bound.subject = @subject)
            RETURNING {Columns}
            """, address, identity, at, audit, cancellationToken);
    }

    public async Task<IReadOnlyList<UserEntry>> ListAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand($"""
            SELECT {Columns} FROM access.user_entry
            ORDER BY role <> 'administrator', email IS NULL, email, created_at, id
            """);
        var entries = new List<UserEntry>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false)) entries.Add(Read(reader));
        return entries;
    }

    public async Task<UserEntry?> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand($"SELECT {Columns} FROM access.user_entry WHERE id = @id");
        command.Parameters.AddWithValue("id", id);
        return await ReadOneAsync(command, cancellationToken).ConfigureAwait(false);
    }

    public async Task<UserEntry?> AddAsync(UserEntry entry, AuditEntry audit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(audit);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var tx = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await using (var insert = new NpgsqlCommand($"""
            INSERT INTO access.user_entry ({Columns})
            VALUES (@id, @email, @status, @role, @issuer, @subject, @account, NULL, @by, @at, NULL)
            ON CONFLICT DO NOTHING
            """, connection, tx))
        {
            AddEntry(insert, entry);
            if (await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 0) return null;
        }

        await PostgresJobQueue.InsertAuditAsync(connection, tx, audit, cancellationToken).ConfigureAwait(false);
        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
        return entry;
    }

    public async Task<EntryChangeResult> ChangeAsync(Guid id, bool remove, Func<UserEntry, int, EntryChangePlan> decide, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(decide);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var tx = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await LockAsync(connection, tx, cancellationToken).ConfigureAwait(false);
        var entry = await ReadForUpdateAsync(connection, tx, "id = @id", c => c.Parameters.AddWithValue("id", id), cancellationToken).ConfigureAwait(false);
        if (entry is null) return new EntryChangeResult(EntryChangeOutcome.NotFound, null);

        var plan = decide(entry, await OtherAdministratorsAsync(connection, tx, entry.Id, cancellationToken).ConfigureAwait(false));
        if (plan.Outcome != EntryChangeOutcome.Changed) return new EntryChangeResult(plan.Outcome, entry);

        try
        {
            if (remove)
            {
                await using var delete = new NpgsqlCommand("DELETE FROM access.user_entry WHERE id = @id", connection, tx);
                delete.Parameters.AddWithValue("id", id);
                await delete.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
            else
            {
                await using var update = new NpgsqlCommand("UPDATE access.user_entry SET status = @status, role = @role WHERE id = @id", connection, tx);
                update.Parameters.AddWithValue("id", id);
                update.Parameters.AddWithValue("status", AccessNames.Of(plan.Status));
                update.Parameters.AddWithValue("role", AccessNames.Of(plan.Role));
                await update.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                entry = entry with { Status = plan.Status, Role = plan.Role };
            }
        }
        catch (PostgresException refused) when (refused.SqlState == LastAdministratorState)
        {
            // The database's own guard: reached only if the rule above and the trigger ever disagree. The trigger wins.
            return new EntryChangeResult(EntryChangeOutcome.LastAdministrator, entry);
        }

        if (plan.Audit is not null) await PostgresJobQueue.InsertAuditAsync(connection, tx, plan.Audit, cancellationToken).ConfigureAwait(false);
        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
        return new EntryChangeResult(EntryChangeOutcome.Changed, entry);
    }

    public async Task<GuardVerdict> RemoveOwnAsync(OidcIdentity identity, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(identity);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var tx = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await LockAsync(connection, tx, cancellationToken).ConfigureAwait(false);
        var own = await ReadOwnForUpdateAsync(connection, tx, identity, cancellationToken).ConfigureAwait(false);
        if (own is null) return GuardVerdict.Allowed;
        var verdict = AccessGuard.CheckLeaving(own.Status, own.Role, await OtherAdministratorsAsync(connection, tx, own.Id, cancellationToken).ConfigureAwait(false));
        if (verdict != GuardVerdict.Allowed) return verdict;
        try
        {
            await using var delete = new NpgsqlCommand("DELETE FROM access.user_entry WHERE id = @id", connection, tx);
            delete.Parameters.AddWithValue("id", own.Id);
            await delete.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (PostgresException refused) when (refused.SqlState == LastAdministratorState)
        {
            return GuardVerdict.LastAdministrator;
        }

        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
        return GuardVerdict.Allowed;
    }

    public async Task<GuardVerdict> CheckLeavingAsync(OidcIdentity identity, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(identity);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var tx = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await LockAsync(connection, tx, cancellationToken).ConfigureAwait(false);
        var own = await ReadOwnForUpdateAsync(connection, tx, identity, cancellationToken).ConfigureAwait(false);
        return own is null ? GuardVerdict.Allowed
            : AccessGuard.CheckLeaving(own.Status, own.Role, await OtherAdministratorsAsync(connection, tx, own.Id, cancellationToken).ConfigureAwait(false));
    }

    public async Task<bool> MarkAccountPendingAsync(Guid id, AuditEntry audit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(audit);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var tx = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await using (var update = new NpgsqlCommand("""
            UPDATE access.user_entry SET account = 'pending', account_error = NULL WHERE id = @id AND status = 'invited' AND email IS NOT NULL
            """, connection, tx))
        {
            update.Parameters.AddWithValue("id", id);
            if (await update.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 0) return false;
        }

        await PostgresJobQueue.InsertAuditAsync(connection, tx, audit, cancellationToken).ConfigureAwait(false);
        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    public async Task<AccountRecorded> RecordAccountAsync(Guid id, string subject, AccountState state, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(subject);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var tx = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await LockAsync(connection, tx, cancellationToken).ConfigureAwait(false);
        await using (var other = new NpgsqlCommand("SELECT EXISTS (SELECT 1 FROM access.user_entry WHERE subject = @subject AND id <> @id)", connection, tx))
        {
            other.Parameters.AddWithValue("id", id);
            other.Parameters.AddWithValue("subject", subject);
            if ((bool)(await other.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!)
            {
                // Is the invitation itself still there? If not, "gone" is the truer answer.
                var still = await ReadForUpdateAsync(connection, tx, "id = @id AND status = 'invited'", c => c.Parameters.AddWithValue("id", id), cancellationToken)
                    .ConfigureAwait(false);
                return still is null ? AccountRecorded.InvitationGone : AccountRecorded.AlreadyListed;
            }
        }

        await using var update = new NpgsqlCommand("""
            UPDATE access.user_entry SET subject = @subject, account = @account, account_error = NULL
            WHERE id = @id AND status = 'invited' AND issuer IS NULL
            """, connection, tx);
        update.Parameters.AddWithValue("id", id);
        update.Parameters.AddWithValue("subject", subject);
        update.Parameters.AddWithValue("account", Name(state));
        if (await update.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 0) return AccountRecorded.InvitationGone;
        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
        return AccountRecorded.Recorded;
    }

    public async Task RecordAccountFailureAsync(Guid id, string errorCode, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(errorCode);
        await using var update = dataSource.CreateCommand("""
            UPDATE access.user_entry SET account = 'failed', account_error = left(@code, 60) WHERE id = @id AND status = 'invited'
            """);
        update.Parameters.AddWithValue("id", id);
        update.Parameters.AddWithValue("code", errorCode);
        await update.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<AddressRecorded> RecordAddressAsync(Guid id, string address, string recordedBy, DateTimeOffset at, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(address);
        ArgumentException.ThrowIfNullOrWhiteSpace(recordedBy);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var tx = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await LockAsync(connection, tx, cancellationToken).ConfigureAwait(false);
        var entry = await ReadForUpdateAsync(connection, tx, "id = @id", c => c.Parameters.AddWithValue("id", id), cancellationToken).ConfigureAwait(false);
        if (entry is null) return AddressRecorded.Gone;
        var recorded = await RecordAddressAsync(connection, tx, entry, address, new Actor(recordedBy, recordedBy), at, cancellationToken).ConfigureAwait(false);
        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
        return recorded;
    }

    public async Task<bool> FoldDuplicateInvitationAsync(
        Guid invitationId, string subject, string address, string foldedBy, DateTimeOffset at, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(subject);
        ArgumentException.ThrowIfNullOrWhiteSpace(address);
        ArgumentException.ThrowIfNullOrWhiteSpace(foldedBy);
        var by = new Actor(foldedBy, foldedBy);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var tx = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await LockAsync(connection, tx, cancellationToken).ConfigureAwait(false);
        // The account's own entry: the bound one before an invitation that waits for it.
        var listed = await ReadForUpdateAsync(connection, tx, "subject = @subject AND id <> @id ORDER BY issuer IS NULL LIMIT 1", c =>
        {
            c.Parameters.AddWithValue("subject", subject);
            c.Parameters.AddWithValue("id", invitationId);
        }, cancellationToken).ConfigureAwait(false);
        if (listed is null) return false;

        // Only an invitation nobody used goes: whoever holds an identity is a person with access and data.
        var invitation = await ReadForUpdateAsync(connection, tx, "id = @id AND status = 'invited' AND issuer IS NULL",
            c => c.Parameters.AddWithValue("id", invitationId), cancellationToken).ConfigureAwait(false);
        if (invitation is not null) await RemoveInvitationAsync(connection, tx, invitation, by, at, cancellationToken).ConfigureAwait(false);
        await RecordAddressAsync(connection, tx, listed, address, by, at, cancellationToken).ConfigureAwait(false);
        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>Rule list-address-v1 on the rows as they are under the list's lock; the caller commits.</summary>
    private static async Task<AddressRecorded> RecordAddressAsync(
        NpgsqlConnection connection, NpgsqlTransaction tx, UserEntry entry, string address, Actor by, DateTimeOffset at, CancellationToken cancellationToken)
    {
        var holder = await ReadForUpdateAsync(connection, tx, "email = @email AND id <> @id", c =>
        {
            c.Parameters.AddWithValue("email", address);
            c.Parameters.AddWithValue("id", entry.Id);
        }, cancellationToken).ConfigureAwait(false);
        var verdict = ListAddressRecord.Decide(entry.Email is not null, entry.Subject,
            holder is null ? null : new AddressHolder(holder.Status, holder.Issuer is not null, holder.Subject));
        if (verdict == AddressVerdict.Unchanged) return AddressRecorded.Unchanged;
        if (verdict == AddressVerdict.Conflict) return AddressRecorded.Conflict;
        if (verdict == AddressVerdict.ReplaceInvitation) await RemoveInvitationAsync(connection, tx, holder!, by, at, cancellationToken).ConfigureAwait(false);

        await using (var update = new NpgsqlCommand("UPDATE access.user_entry SET email = @email WHERE id = @id AND email IS NULL", connection, tx))
        {
            update.Parameters.AddWithValue("id", entry.Id);
            update.Parameters.AddWithValue("email", address);
            await update.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        // On record that the entry got an address and from whom; which address is not for the change log (it must go when the entry goes).
        await PostgresJobQueue.InsertAuditAsync(connection, tx,
            AuditEntry.UserList(Guid.CreateVersion7(at), at, by, AuditAction.UserAddressRecorded, entry.Id, null, null), cancellationToken).ConfigureAwait(false);
        return verdict == AddressVerdict.ReplaceInvitation ? AddressRecorded.InvitationReplaced : AddressRecorded.Recorded;
    }

    private static async Task RemoveInvitationAsync(
        NpgsqlConnection connection, NpgsqlTransaction tx, UserEntry invitation, Actor by, DateTimeOffset at, CancellationToken cancellationToken)
    {
        await using (var delete = new NpgsqlCommand("DELETE FROM access.user_entry WHERE id = @id AND status = 'invited' AND issuer IS NULL", connection, tx))
        {
            delete.Parameters.AddWithValue("id", invitation.Id);
            await delete.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await PostgresJobQueue.InsertAuditAsync(connection, tx, AuditEntry.UserList(Guid.CreateVersion7(at), at, by, AuditAction.UserRemoved, invitation.Id,
            $"{AccessNames.Of(invitation.Role)}, {AccessNames.Of(invitation.Status)}", null), cancellationToken).ConfigureAwait(false);
    }

    public async Task<UserEntry> EnsureListedAsync(
        string? email, string subject, AccessRole role, string listedBy, Guid newId, DateTimeOffset at, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(subject);
        ArgumentException.ThrowIfNullOrWhiteSpace(listedBy);
        // FR-110: on record as whoever listed the account ("setup", the developer command) — no person acts here.
        var by = new Actor(listedBy, listedBy);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var tx = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await LockAsync(connection, tx, cancellationToken).ConfigureAwait(false);
        // The entry of this account first (bound before unbound), else the invitation for this address.
        var existing = await ReadForUpdateAsync(connection, tx, "subject = @subject ORDER BY issuer IS NULL LIMIT 1",
                c => c.Parameters.AddWithValue("subject", subject), cancellationToken).ConfigureAwait(false)
            ?? (email is null ? null : await ReadForUpdateAsync(connection, tx, "email = @email", c => c.Parameters.AddWithValue("email", email), cancellationToken)
                .ConfigureAwait(false));

        UserEntry result;
        if (existing is null)
        {
            result = new UserEntry(newId, email, UserStatus.Invited, role, null, subject, AccountState.Created, null, listedBy, at, null);
            await using var insert = new NpgsqlCommand($"""
                INSERT INTO access.user_entry ({Columns})
                VALUES (@id, @email, @status, @role, @issuer, @subject, @account, NULL, @by, @at, NULL)
                """, connection, tx);
            AddEntry(insert, result);
            await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            await PostgresJobQueue.InsertAuditAsync(connection, tx,
                AuditEntry.UserList(Guid.CreateVersion7(at), at, by, AuditAction.UserInvited, result.Id, null, AccessNames.Of(role)), cancellationToken).ConfigureAwait(false);
        }
        else
        {
            // Never lowers a role; never touches a bound identity; an invitation for this address takes the account's subject.
            var raised = (AccessRole)Math.Max((int)existing.Role, (int)role);
            var takesSubject = existing is { Status: UserStatus.Invited, Issuer: null };
            result = existing with
            {
                Role = raised,
                Subject = takesSubject ? subject : existing.Subject,
                Account = takesSubject ? AccountState.Created : existing.Account,
                AccountError = takesSubject ? null : existing.AccountError,
            };
            await using var update = new NpgsqlCommand("""
                UPDATE access.user_entry SET role = @role, subject = @subject, account = @account, account_error = @error WHERE id = @id
                """, connection, tx);
            update.Parameters.AddWithValue("id", result.Id);
            update.Parameters.AddWithValue("role", AccessNames.Of(result.Role));
            update.Parameters.AddWithValue("subject", (object?)result.Subject ?? DBNull.Value);
            update.Parameters.AddWithValue("account", Name(result.Account));
            update.Parameters.AddWithValue("error", (object?)result.AccountError ?? DBNull.Value);
            await update.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            if (raised != existing.Role)
            {
                await PostgresJobQueue.InsertAuditAsync(connection, tx, AuditEntry.UserList(Guid.CreateVersion7(at), at, by, AuditAction.UserRoleChanged, result.Id,
                    AccessNames.Of(existing.Role), AccessNames.Of(raised)), cancellationToken).ConfigureAwait(false);
            }

            // The entry of this very account that has no address (adopted from before the list) gets the one it is listed with.
            if (email is not null && result.Email is null && string.Equals(result.Subject, subject, StringComparison.Ordinal)
                && await RecordAddressAsync(connection, tx, result, email, by, at, cancellationToken).ConfigureAwait(false)
                    is AddressRecorded.Recorded or AddressRecorded.InvitationReplaced)
            {
                result = result with { Email = email };
            }
        }

        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
        return result;
    }

    public static string Name(AccountState state) => state switch
    {
        AccountState.None => "none",
        AccountState.Pending => "pending",
        AccountState.Created => "created",
        AccountState.Linked => "linked",
        AccountState.Failed => "failed",
        _ => throw new ArgumentOutOfRangeException(nameof(state), state, null),
    };

    public static AccountState ParseAccount(string name) => Enum.GetValues<AccountState>().Single(s => Name(s) == name);

    /// <summary>One conditional UPDATE binds an invitation; its audit row (targeted at the entry it turned out to be) lands with it.</summary>
    private async Task<UserEntry?> BindAsync(string sql, string? address, OidcIdentity identity, DateTimeOffset at, AuditEntry audit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(audit);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var tx = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await LockAsync(connection, tx, cancellationToken).ConfigureAwait(false);
        UserEntry? bound;
        await using (var update = new NpgsqlCommand(sql, connection, tx))
        {
            update.Parameters.AddWithValue("issuer", identity.Issuer);
            update.Parameters.AddWithValue("subject", identity.Subject);
            update.Parameters.AddWithValue("at", at);
            if (address is not null) update.Parameters.AddWithValue("email", address);
            bound = await ReadOneAsync(update, cancellationToken).ConfigureAwait(false);
        }

        if (bound is null) return null;
        await PostgresJobQueue.InsertAuditAsync(connection, tx, audit with { Target = AuditEntry.UserTarget(bound.Id) }, cancellationToken).ConfigureAwait(false);
        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
        return bound;
    }

    private static async Task LockAsync(NpgsqlConnection connection, NpgsqlTransaction tx, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand("SELECT pg_advisory_xact_lock(@k)", connection, tx);
        command.Parameters.AddWithValue("k", ListLock);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static Task<UserEntry?> ReadOwnForUpdateAsync(NpgsqlConnection connection, NpgsqlTransaction tx, OidcIdentity identity, CancellationToken cancellationToken) =>
        ReadForUpdateAsync(connection, tx, "issuer = @issuer AND subject = @subject", c =>
        {
            c.Parameters.AddWithValue("issuer", identity.Issuer);
            c.Parameters.AddWithValue("subject", identity.Subject);
        }, cancellationToken);

    /// <summary><paramref name="where"/> is one of this class's constant conditions; values are always parameters.</summary>
    private static async Task<UserEntry?> ReadForUpdateAsync(
        NpgsqlConnection connection, NpgsqlTransaction tx, string where, Action<NpgsqlCommand> bind, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand($"SELECT {Columns} FROM access.user_entry WHERE {where} FOR UPDATE", connection, tx);
        bind(command);
        return await ReadOneAsync(command, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<int> OtherAdministratorsAsync(NpgsqlConnection connection, NpgsqlTransaction tx, Guid except, CancellationToken cancellationToken)
    {
        await using var count = new NpgsqlCommand("""
            SELECT count(*)::int FROM access.user_entry WHERE status = 'active' AND role = 'administrator' AND id <> @id
            """, connection, tx);
        count.Parameters.AddWithValue("id", except);
        return (int)(await count.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
    }

    private static async Task<UserEntry?> ReadOneAsync(NpgsqlCommand command, CancellationToken cancellationToken)
    {
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? Read(reader) : null;
    }

    private static UserEntry Read(NpgsqlDataReader reader) => new(
        reader.GetGuid(0),
        reader.IsDBNull(1) ? null : reader.GetString(1),
        AccessNames.ParseStatus(reader.GetString(2)) ?? throw new InvalidOperationException("Unknown status in access.user_entry."),
        AccessNames.ParseRole(reader.GetString(3)) ?? throw new InvalidOperationException("Unknown role in access.user_entry."),
        reader.IsDBNull(4) ? null : reader.GetString(4),
        reader.IsDBNull(5) ? null : reader.GetString(5),
        ParseAccount(reader.GetString(6)),
        reader.IsDBNull(7) ? null : reader.GetString(7),
        reader.IsDBNull(8) ? null : reader.GetString(8),
        reader.GetFieldValue<DateTimeOffset>(9),
        reader.IsDBNull(10) ? null : reader.GetFieldValue<DateTimeOffset>(10));

    private static void AddEntry(NpgsqlCommand command, UserEntry entry)
    {
        command.Parameters.AddWithValue("id", entry.Id);
        command.Parameters.AddWithValue("email", (object?)entry.Email ?? DBNull.Value);
        command.Parameters.AddWithValue("status", AccessNames.Of(entry.Status));
        command.Parameters.AddWithValue("role", AccessNames.Of(entry.Role));
        command.Parameters.AddWithValue("issuer", (object?)entry.Issuer ?? DBNull.Value);
        command.Parameters.AddWithValue("subject", (object?)entry.Subject ?? DBNull.Value);
        command.Parameters.AddWithValue("account", Name(entry.Account));
        command.Parameters.AddWithValue("by", (object?)entry.InvitedBy ?? DBNull.Value);
        command.Parameters.AddWithValue("at", entry.CreatedAt);
    }
}
