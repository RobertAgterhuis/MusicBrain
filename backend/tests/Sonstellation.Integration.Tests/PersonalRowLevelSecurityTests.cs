using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Personal;
using Sonstellation.Infrastructure.Personal;
using Testcontainers.PostgreSql;

namespace Sonstellation.Integration.Tests;

/// <summary>A throwaway PostgreSQL 19 with only the personal migrations, connected as the image's superuser (as the API is locally).</summary>
public sealed class PersonalDatabase : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:19.0@sha256:4ea94de574c17f0372722806c949757050fbb1cd7648410fe45d6bba275cc00e").Build();

    public ServiceProvider Services { get; private set; } = null!;

    public string ConnectionString => _postgres.GetConnectionString();

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddNpgsqlDataSource(_postgres.GetConnectionString());
        // D-57: own AI keys are encrypted with Data Protection; a key ring in memory, one for the whole fixture.
        services.AddSingleton<Microsoft.AspNetCore.DataProtection.IDataProtectionProvider>(new Microsoft.AspNetCore.DataProtection.EphemeralDataProtectionProvider());
        services.AddSonstellationPersonal();
        Services = services.BuildServiceProvider();
        // The API's context is guarded (PersonalSessionGuard); migrations run as the migrator does, without the guard.
        var migrator = new ServiceCollection().AddNpgsqlDataSource(_postgres.GetConnectionString()).AddPersonalDbContext().BuildServiceProvider();
        await using (migrator)
        {
            await using var scope = migrator.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<PersonalDbContext>().Database.MigrateAsync();
        }
    }

    public async Task DisposeAsync()
    {
        await Services.DisposeAsync();
        await _postgres.DisposeAsync();
    }
}

/// <summary>
/// NFR-05, second enforcement of owner-access-v1 (Critical tier): row-level security is forced on every personal table and holds even though
/// the API connects as a superuser, because <see cref="PersonalSession"/> runs each unit of work as a role that cannot bypass it.
/// </summary>
public sealed class PersonalRowLevelSecurityTests(PersonalDatabase database) : IClassFixture<PersonalDatabase>
{
    private static readonly DateTimeOffset Now = new(2026, 12, 6, 10, 0, 0, TimeSpan.Zero);
    private const string Issuer = "https://keycloak.test/realms/sonstellation";

    [Fact]
    public async Task The_first_request_creates_the_account_and_later_ones_find_the_same_account()
    {
        var identity = Identity("first-" + Guid.NewGuid());
        var first = await EnsureAsync(identity, Guid.NewGuid());
        var again = await EnsureAsync(identity, Guid.NewGuid());

        Assert.Equal(first.Id, again.Id);
        Assert.Equal(Now, again.CreatedAt);
        Assert.Equal(1, await CountAsSuperuserAsync("SELECT count(*) FROM personal.user_account WHERE subject = @s", identity.Subject));
    }

    [Fact]
    public async Task Concurrent_first_requests_of_one_person_end_with_one_account()
    {
        var identity = Identity("race-" + Guid.NewGuid());
        var users = await Task.WhenAll(Enumerable.Range(0, 12).Select(_ => EnsureAsync(identity, Guid.NewGuid())));

        Assert.Single(users.Select(u => u.Id).Distinct());
        Assert.Equal(1, await CountAsSuperuserAsync("SELECT count(*) FROM personal.user_account WHERE subject = @s", identity.Subject));
    }

    [Fact]
    public async Task Without_a_caller_no_row_is_visible_even_to_unscoped_sql()
    {
        await EnsureAsync(Identity("someone-" + Guid.NewGuid()), Guid.NewGuid());
        Assert.True(await CountAsSuperuserAsync("SELECT count(*) FROM personal.user_account") > 0);

        // The role without any app.* setting: what a forgotten scope would look like.
        Assert.Equal(0, await CountAsRoleAsync(settings: [], "SELECT count(*) FROM personal.user_account"));
    }

    [Fact]
    public async Task The_context_refuses_every_command_outside_a_unit_of_work()
    {
        await using var scope = database.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PersonalDbContext>();

        await Assert.ThrowsAsync<InvalidOperationException>(() => db.Accounts.CountAsync());
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.Database.ExecuteSqlAsync($"DELETE FROM personal.user_account"));
        Assert.True(await CountAsSuperuserAsync("SELECT 1") == 1);
    }

    [Fact]
    public async Task An_owner_cannot_rewrite_the_identity_of_an_account()
    {
        var a = await EnsureAsync(Identity("rewrite-" + Guid.NewGuid()), Guid.NewGuid());
        await using var scope = database.Services.CreateAsyncScope();
        var session = scope.ServiceProvider.GetRequiredService<PersonalSession>();

        var refused = await Assert.ThrowsAsync<PostgresException>(() => session.AsOwnerAsync(a.Id,
            (db, ct) => db.Database.ExecuteSqlAsync($"UPDATE personal.user_account SET subject = {"someone-not-yet-signed-in"}", ct), default));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, refused.SqlState);
    }

    [Fact]
    public async Task An_empty_identity_is_refused_by_the_database()
    {
        await using var connection = await database.Services.GetRequiredService<NpgsqlDataSource>().OpenConnectionAsync();
        await using var command = new NpgsqlCommand(
            "INSERT INTO personal.user_account (id, issuer, subject, created_at) VALUES (gen_random_uuid(), '', '', now())", connection);
        var refused = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync());
        Assert.Equal(PostgresErrorCodes.CheckViolation, refused.SqlState);
    }

    [Fact]
    public async Task An_owner_sees_and_changes_only_their_own_account()
    {
        var a = await EnsureAsync(Identity("a-" + Guid.NewGuid()), Guid.NewGuid());
        var b = await EnsureAsync(Identity("b-" + Guid.NewGuid()), Guid.NewGuid());

        await using var scope = database.Services.CreateAsyncScope();
        var session = scope.ServiceProvider.GetRequiredService<PersonalSession>();
        // Deliberately unscoped SQL: no WHERE on the owner. Row-level security alone keeps B out.
        var visible = await session.AsOwnerAsync(a.Id, (db, ct) => db.Accounts.Select(x => x.Id).ToListAsync(ct), default);
        Assert.Equal([a.Id.Value], visible);

        var deleted = await session.AsOwnerAsync(a.Id, (db, ct) => db.Database.ExecuteSqlAsync($"DELETE FROM personal.user_account WHERE id = {b.Id.Value}", ct), default);
        Assert.Equal(0, deleted);
        Assert.Equal(1, await CountAsSuperuserAsync("SELECT count(*) FROM personal.user_account WHERE id = @s::uuid", b.Id.Value.ToString()));
    }

    [Fact]
    public async Task An_owner_cannot_write_a_row_for_someone_else()
    {
        var a = await EnsureAsync(Identity("writer-" + Guid.NewGuid()), Guid.NewGuid());
        await using var scope = database.Services.CreateAsyncScope();
        var session = scope.ServiceProvider.GetRequiredService<PersonalSession>();

        var refused = await Assert.ThrowsAsync<PostgresException>(() => session.AsOwnerAsync(a.Id,
            (db, ct) => db.Database.ExecuteSqlAsync(
                $"INSERT INTO personal.user_account (id, issuer, subject, created_at) VALUES ({Guid.NewGuid()}, {Issuer}, {"intruder"}, {Now})", ct), default));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, refused.SqlState);
    }

    [Fact]
    public async Task Every_personal_table_has_forced_row_level_security_and_a_policy()
    {
        await using var connection = await database.Services.GetRequiredService<NpgsqlDataSource>().OpenConnectionAsync();
        await using var command = new NpgsqlCommand("""
            SELECT c.relname, c.relrowsecurity, c.relforcerowsecurity, (SELECT count(*) FROM pg_policy p WHERE p.polrelid = c.oid)
            FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
            WHERE n.nspname = 'personal' AND c.relkind IN ('r', 'p') AND c.relname <> '__ef_migrations_history'
            ORDER BY c.relname
            """, connection);
        await using var reader = await command.ExecuteReaderAsync();
        var tables = new List<string>();
        while (await reader.ReadAsync())
        {
            var table = reader.GetString(0);
            tables.Add(table);
            Assert.True(reader.GetBoolean(1), $"{table}: row-level security is not enabled");
            Assert.True(reader.GetBoolean(2), $"{table}: row-level security is not forced");
            Assert.True(reader.GetInt64(3) > 0, $"{table}: no policy");
        }

        Assert.Contains("user_account", tables);
    }

    [Fact]
    public async Task The_personal_role_cannot_bypass_policies_and_cannot_read_the_migration_history()
    {
        Assert.Equal(1, await CountAsSuperuserAsync(
            "SELECT count(*) FROM pg_roles WHERE rolname = @s AND NOT rolsuper AND NOT rolbypassrls AND NOT rolcanlogin", PersonalSession.Role));
        var refused = await Assert.ThrowsAsync<PostgresException>(() => CountAsRoleAsync([], "SELECT count(*) FROM personal.__ef_migrations_history"));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, refused.SqlState);
    }

    // Slice 4.0l: the settings and the role switch are one statement; inside the unit of work both hold.
    [Fact]
    public async Task Inside_a_unit_of_work_the_role_and_every_setting_are_in_place()
    {
        var a = await EnsureAsync(Identity("inside-" + Guid.NewGuid()), Guid.NewGuid());
        await using var scope = database.Services.CreateAsyncScope();
        var session = scope.ServiceProvider.GetRequiredService<PersonalSession>();

        var asOwner = await session.AsOwnerAsync(a.Id, (db, ct) => ScalarAsync(db, "SELECT current_user || '|' || current_setting('app.user_id')", ct), default);
        var asRetention = await session.AsTrailRetentionAsync(new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero),
            (db, ct) => ScalarAsync(db, "SELECT current_user || '|' || current_setting('app.purpose') || '|' || current_setting('app.retention_cutoff')", ct), default);

        Assert.Equal($"{PersonalSession.Role}|{a.Id.Value:D}", asOwner);
        Assert.Equal($"{PersonalSession.Role}|trail-retention|2026-01-02T03:04:05.0000000Z", asRetention);
    }

    private static async Task<string> ScalarAsync(PersonalDbContext db, string sql, CancellationToken cancellationToken)
    {
        await using var command = db.Database.GetDbConnection().CreateCommand();
        command.Transaction = Microsoft.EntityFrameworkCore.Storage.DbContextTransactionExtensions.GetDbTransaction(db.Database.CurrentTransaction!);
        command.CommandText = sql;
        return (string)(await command.ExecuteScalarAsync(cancellationToken))!;
    }

    [Fact]
    public async Task A_unit_of_work_leaves_neither_the_role_nor_the_caller_on_the_connection()
    {
        var a = await EnsureAsync(Identity("pool-" + Guid.NewGuid()), Guid.NewGuid());
        await using var scope = database.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PersonalDbContext>();
        await db.Database.OpenConnectionAsync();
        await scope.ServiceProvider.GetRequiredService<PersonalSession>().AsOwnerAsync(a.Id, (d, ct) => d.Accounts.CountAsync(ct), default);

        await using var command = db.Database.GetDbConnection().CreateCommand();
        command.CommandText = "SELECT current_user || '|' || coalesce(current_setting('app.user_id', true), '')";
        Assert.Equal("postgres|", await command.ExecuteScalarAsync());
    }

    [Fact]
    public async Task A_unit_of_work_cannot_be_nested()
    {
        var a = await EnsureAsync(Identity("nest-" + Guid.NewGuid()), Guid.NewGuid());
        await using var scope = database.Services.CreateAsyncScope();
        var session = scope.ServiceProvider.GetRequiredService<PersonalSession>();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            session.AsOwnerAsync(a.Id, (_, ct) => session.AsOwnerAsync(a.Id, (_, _) => Task.FromResult(1), ct), default));
    }

    private static OidcIdentity Identity(string subject) => OidcIdentity.From(Issuer, subject)!;

    private async Task<User> EnsureAsync(OidcIdentity identity, Guid newId)
    {
        await using var scope = database.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IPersonalAccountStore>().EnsureAsync(identity, newId, Now, default);
    }

    private async Task<long> CountAsSuperuserAsync(string sql, string? parameter = null)
    {
        await using var connection = await database.Services.GetRequiredService<NpgsqlDataSource>().OpenConnectionAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        if (parameter is not null) command.Parameters.AddWithValue("s", parameter);
        return Convert.ToInt64(await command.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture);
    }

    private async Task<long> CountAsRoleAsync(IReadOnlyList<(string Key, string Value)> settings, string sql)
    {
        await using var connection = await database.Services.GetRequiredService<NpgsqlDataSource>().OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        foreach (var (key, value) in settings)
        {
            await using var set = new NpgsqlCommand("SELECT set_config(@k, @v, true)", connection, transaction);
            set.Parameters.AddWithValue("k", key);
            set.Parameters.AddWithValue("v", value);
            await set.ExecuteNonQueryAsync();
        }

        await using (var role = new NpgsqlCommand("SET LOCAL ROLE " + PersonalSession.Role, connection, transaction))
        {
            await role.ExecuteNonQueryAsync();
        }

        await using var command = new NpgsqlCommand(sql, connection, transaction);
        return Convert.ToInt64(await command.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture);
    }
}
