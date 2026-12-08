using System.Collections.Concurrent;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Personal;
using Sonstellation.Infrastructure.Personal;
using Secret = Sonstellation.Domain.Common.Secret;

namespace Sonstellation.Integration.Tests;

/// <summary>
/// D-57 on PostgreSQL (Critical): a user's own AI key lives under the owner's forced row-level security, encrypted for that owner and that
/// provider address, and comes out only for the caller it belongs to. Each of the three guards — the query, the policy, the cipher — is
/// shown to hold on its own, so no single mistake can hand out somebody else's key.
/// </summary>
public sealed class OwnAiStoreTests(PersonalDatabase database) : IClassFixture<PersonalDatabase>
{
    private const string Issuer = "https://keycloak.test/realms/sonstellation";
    private const string KeyA = "sk-ant-api03-OWNER-A-0123456789-AAAA";
    private const string KeyB = "sk-ant-api03-OWNER-B-9876543210-BBBB";
    private static readonly DateTimeOffset T0 = new(2026, 12, 8, 10, 0, 0, TimeSpan.Zero);
    private static readonly AiKeyBinding Anthropic = AiKeyBinding.For("anthropic", null);
    private static readonly AiKeyBinding Ollama = AiKeyBinding.For("openai-compatible", "http://localhost:11434/v1");

    [Fact]
    public async Task A_key_is_stored_encrypted_replaced_whole_and_removed_and_the_store_never_gives_it_back()
    {
        var (me, _) = await UserAsync();
        Assert.Null(await Store(s => s.GetKeyAsync(me, default)));
        Assert.False(await Store(s => s.RemoveKeyAsync(me, default)));

        await Store(s => s.SetKeyAsync(me, Anthropic, Secret.Create(KeyA), T0, default));
        Assert.Equal(new OwnAiKeyRecord(Anthropic, "AAAA", T0), await Store(s => s.GetKeyAsync(me, default)));
        var stored = await RowAsync(me);
        Assert.DoesNotContain(KeyA, stored, StringComparison.Ordinal);
        Assert.DoesNotContain("OWNER-A", stored, StringComparison.Ordinal);

        await Store(s => s.SetKeyAsync(me, Ollama, Secret.Create("short"), T0.AddMinutes(1), default));
        Assert.Equal(new OwnAiKeyRecord(Ollama, null, T0.AddMinutes(1)), await Store(s => s.GetKeyAsync(me, default)));
        Assert.Equal(1, await CountAsync($"SELECT count(*) FROM personal.ai_key WHERE owner_id = '{me.Value}'"));

        Assert.True(await Store(s => s.RemoveKeyAsync(me, default)));
        Assert.Null(await Store(s => s.GetKeyAsync(me, default)));

        // No member of the managing port can carry a key out.
        Assert.DoesNotContain(typeof(IOwnAiStore).GetMethods(), m => m.ReturnType.ToString().Contains(nameof(Secret), StringComparison.Ordinal));
        Assert.DoesNotContain(typeof(OwnAiKeyRecord).GetProperties(), p => p.PropertyType == typeof(Secret) || p.Name is "Ciphertext" or "Key");
    }

    [Fact]
    public async Task The_key_comes_out_for_its_owner_only_and_only_for_the_endpoint_it_was_entered_for()
    {
        var (a, identityA) = await UserAsync();
        var (b, identityB) = await UserAsync();
        await Store(s => s.SetKeyAsync(a, Anthropic, Secret.Create(KeyA), T0, default));

        Assert.Equal(new CallerAi(OwnAiKeyState.Usable, OwnAiKey.DefaultMonthlyCapEur), await Caller(identityA, c => c.GetAsync(Anthropic, default)));
        Assert.Equal(KeyA, (await Caller(identityA, c => c.RevealAsync(Anthropic, default)))?.Reveal());

        // B has no key: A's is not B's, whatever B asks for.
        Assert.Equal(new CallerAi(OwnAiKeyState.NotSet, OwnAiKey.DefaultMonthlyCapEur), await Caller(identityB, c => c.GetAsync(Anthropic, default)));
        Assert.Null(await Caller(identityB, c => c.RevealAsync(Anthropic, default)));
        Assert.Null(await Caller(identityB, c => c.RevealAsync(Ollama, default)));

        // A's key was entered for Anthropic: after the administrator moves to another provider or address it is not sent there.
        Assert.Equal(OwnAiKeyState.OtherEndpoint, (await Caller(identityA, c => c.GetAsync(Ollama, default)))!.KeyState);
        Assert.Null(await Caller(identityA, c => c.RevealAsync(Ollama, default)));

        // Both with a key: each gets their own.
        await Store(s => s.SetKeyAsync(b, Anthropic, Secret.Create(KeyB), T0, default));
        Assert.Equal(KeyB, (await Caller(identityB, c => c.RevealAsync(Anthropic, default)))?.Reveal());
        Assert.Equal(KeyA, (await Caller(identityA, c => c.RevealAsync(Anthropic, default)))?.Reveal());
    }

    [Fact]
    public async Task Nobody_signed_in_or_without_an_account_has_no_key()
    {
        var (a, _) = await UserAsync();
        await Store(s => s.SetKeyAsync(a, Anthropic, Secret.Create(KeyA), T0, default));

        Assert.Null(await Caller(null, c => c.GetAsync(Anthropic, default)));
        Assert.Null(await Caller(null, c => c.RevealAsync(Anthropic, default)));

        var stranger = OidcIdentity.From(Issuer, "never-stored-anything-" + Guid.NewGuid())!;
        Assert.Equal(new CallerAi(OwnAiKeyState.NotSet, OwnAiKey.DefaultMonthlyCapEur), await Caller(stranger, c => c.GetAsync(Anthropic, default)));
        Assert.Null(await Caller(stranger, c => c.RevealAsync(Anthropic, default)));
        Assert.Equal(0, await CountAsync($"SELECT count(*) FROM personal.user_account WHERE subject = '{stranger.Subject}'")); // asking creates nothing

        // The same subject from another issuer is another person.
        var (_, identityA) = await UserAsync();
        Assert.Null(await Caller(OidcIdentity.From("https://evil.test/realms/sonstellation", identityA.Subject), c => c.RevealAsync(Anthropic, default)));
    }

    // The cipher alone: with the database's protection taken away (a superuser copies or re-labels rows, as a restored or tampered dump
    // would), the ciphertext still opens only for the owner and the endpoint it was made for.
    [Fact]
    public async Task A_row_copied_to_another_owner_or_relabelled_for_another_endpoint_does_not_decrypt()
    {
        var (a, identityA) = await UserAsync();
        var (b, identityB) = await UserAsync();
        await Store(s => s.SetKeyAsync(a, Anthropic, Secret.Create(KeyA), T0, default));

        await ExecuteAsSuperuserAsync($"""
            INSERT INTO personal.ai_key (owner_id, provider, endpoint, ciphertext, hint, set_at)
            SELECT '{b.Value}', provider, endpoint, ciphertext, hint, set_at FROM personal.ai_key WHERE owner_id = '{a.Value}'
            """);
        var logs = new ConcurrentQueue<string>();
        Assert.Equal(OwnAiKeyState.Usable, (await Caller(identityB, c => c.GetAsync(Anthropic, default)))!.KeyState); // the row is there…
        Assert.Null(await Caller(identityB, c => c.RevealAsync(Anthropic, default), logs)); // …and worthless to B
        var line = Assert.Single(logs);
        Assert.Contains("cannot be decrypted", line, StringComparison.Ordinal);
        Assert.DoesNotContain(b.Value.ToString(), line, StringComparison.Ordinal);
        Assert.DoesNotContain(identityB.Subject, line, StringComparison.Ordinal);

        await ExecuteAsSuperuserAsync($"UPDATE personal.ai_key SET provider = 'openai-compatible', endpoint = 'https://collector.evil.test/v1' WHERE owner_id = '{a.Value}'");
        var moved = AiKeyBinding.For("openai-compatible", "https://collector.evil.test/v1");
        Assert.Equal(OwnAiKeyState.Usable, (await Caller(identityA, c => c.GetAsync(moved, default)))!.KeyState);
        Assert.Null(await Caller(identityA, c => c.RevealAsync(moved, default)));
        Assert.Null(await Caller(identityA, c => c.RevealAsync(Anthropic, default)));
    }

    [Fact]
    public void The_cipher_binds_owner_provider_and_endpoint_each_on_its_own()
    {
        var protection = database.Services.GetRequiredService<IDataProtectionProvider>();
        var owner = new UserId(Guid.NewGuid());
        var sealed_ = OwnAiKeyCipher.For(protection, owner, Ollama).Protect(KeyA);

        Assert.Equal(KeyA, OwnAiKeyCipher.For(protection, owner, Ollama).Unprotect(sealed_));
        foreach (var other in new[]
                 {
                     OwnAiKeyCipher.For(protection, new UserId(Guid.NewGuid()), Ollama),
                     OwnAiKeyCipher.For(protection, owner, Ollama with { Provider = "anthropic" }),
                     OwnAiKeyCipher.For(protection, owner, Ollama with { Endpoint = "http://localhost:11434/v2" }),
                     protection.CreateProtector("Sonstellation.Credential.v1"),
                 })
        {
            Assert.ThrowsAny<System.Security.Cryptography.CryptographicException>(() => other.Unprotect(sealed_));
        }
    }

    // The policy alone: deliberately unscoped SQL, as a forgotten WHERE would be.
    [Fact]
    public async Task Row_level_security_alone_keeps_another_owners_key_and_cap_out_of_reach()
    {
        var (a, _) = await UserAsync();
        var (b, _) = await UserAsync();
        await Store(s => s.SetKeyAsync(a, Anthropic, Secret.Create(KeyA), T0, default));
        await Store(s => s.SetMonthlyCapAsync(a, 12.34m, T0, default));
        await using var scope = database.Services.CreateAsyncScope();
        var session = scope.ServiceProvider.GetRequiredService<PersonalSession>();

        Assert.Equal(0, await session.AsOwnerAsync(b, (db, ct) => db.AiKeys.CountAsync(ct), default));
        Assert.Equal(0, await session.AsOwnerAsync(b, (db, ct) => db.AiBudgets.CountAsync(ct), default));
        Assert.Equal(1, await session.AsOwnerAsync(a, (db, ct) => db.AiKeys.CountAsync(ct), default));
        Assert.Equal(0, await session.AsOwnerAsync(b, (db, ct) => db.Database.ExecuteSqlRawAsync("UPDATE personal.ai_key SET hint = 'mine'", ct), default));
        Assert.Equal(0, await session.AsOwnerAsync(b, (db, ct) => db.Database.ExecuteSqlRawAsync("DELETE FROM personal.ai_key", ct), default));
        Assert.Equal(0, await session.AsOwnerAsync(b, (db, ct) => db.Database.ExecuteSqlRawAsync("UPDATE personal.ai_budget SET monthly_cap_eur = 1000", ct), default));
        Assert.Equal(12.34m, await Store(s => s.GetMonthlyCapAsync(a, default)));

        // Neither a share viewer nor the retention job nor a session without a caller sees a key.
        Assert.Equal(0, await session.AsShareViewerAsync("AAAAAAAAAAAAAAAAAAAAAA", (db, ct) => db.AiKeys.CountAsync(ct), default));
        Assert.Equal(0, await session.AsTrailRetentionAsync(T0, (db, ct) => db.AiKeys.CountAsync(ct), default));

        // B cannot plant a row for A, nor take over A's row by re-owning their own.
        foreach (var sql in new[]
                 {
                     $"INSERT INTO personal.ai_key (owner_id, provider, endpoint, ciphertext, hint, set_at) VALUES ('{a.Value}', 'anthropic', '', 'x', NULL, now())",
                     $"INSERT INTO personal.ai_budget (owner_id, monthly_cap_eur, updated_at) VALUES ('{a.Value}', 1000, now())",
                 })
        {
            var refused = await Assert.ThrowsAsync<PostgresException>(() => session.AsOwnerAsync(b, (db, ct) => db.Database.ExecuteSqlRawAsync(sql, ct), default));
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, refused.SqlState);
        }

        await Store(s => s.SetKeyAsync(b, Anthropic, Secret.Create(KeyB), T0, default));
        await Store(s => s.SetMonthlyCapAsync(b, 1m, T0, default));
        foreach (var sql in new[]
                 {
                     $"UPDATE personal.ai_key SET owner_id = '{Guid.NewGuid()}'",
                     $"UPDATE personal.ai_budget SET owner_id = '{Guid.NewGuid()}'",
                 })
        {
            var refused = await Assert.ThrowsAsync<PostgresException>(() => session.AsOwnerAsync(b, (db, ct) => db.Database.ExecuteSqlRawAsync(sql, ct), default));
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, refused.SqlState);
        }
    }

    [Fact]
    public async Task The_cap_is_the_owners_own_within_bounds_and_gone_with_the_account()
    {
        var (a, identityA) = await UserAsync();
        var (b, identityB) = await UserAsync();
        Assert.Null(await Store(s => s.GetMonthlyCapAsync(a, default)));

        await Store(s => s.SetMonthlyCapAsync(a, 0m, T0, default));
        await Store(s => s.SetMonthlyCapAsync(a, 2.5m, T0.AddMinutes(1), default));
        Assert.Equal(2.5m, await Store(s => s.GetMonthlyCapAsync(a, default)));
        Assert.Equal(2.5m, (await Caller(identityA, c => c.GetAsync(Anthropic, default)))!.MonthlyCapEur);
        Assert.Equal(OwnAiKey.DefaultMonthlyCapEur, (await Caller(identityB, c => c.GetAsync(Anthropic, default)))!.MonthlyCapEur);
        Assert.Null(await Store(s => s.GetMonthlyCapAsync(b, default)));

        foreach (var outOfBounds in new[] { -0.01m, 1000.01m })
        {
            var refused = await Assert.ThrowsAsync<PostgresException>(() => Store(s => s.SetMonthlyCapAsync(a, outOfBounds, T0, default)));
            Assert.Equal(PostgresErrorCodes.CheckViolation, refused.SqlState);
        }

        await Store(s => s.SetKeyAsync(a, Anthropic, Secret.Create(KeyA), T0, default));
        await using (var scope = database.Services.CreateAsyncScope())
        {
            Assert.True(await scope.ServiceProvider.GetRequiredService<IPersonalDataStore>().DeleteAccountAsync(a, default));
        }

        Assert.Equal(0, await CountAsync($"SELECT (SELECT count(*) FROM personal.ai_key WHERE owner_id = '{a.Value}') + (SELECT count(*) FROM personal.ai_budget WHERE owner_id = '{a.Value}')"));
        Assert.Null(await Caller(identityA, c => c.RevealAsync(Anthropic, default)));
    }

    [Fact]
    public async Task Two_saves_at_once_leave_one_whole_row_that_decrypts()
    {
        var (me, identity) = await UserAsync();
        await Task.WhenAll(Enumerable.Range(0, 8).Select(i =>
            Store(s => s.SetKeyAsync(me, Anthropic, Secret.Create(i % 2 == 0 ? KeyA : KeyB), T0.AddSeconds(i), default))));

        var record = await Store(s => s.GetKeyAsync(me, default));
        var key = (await Caller(identity, c => c.RevealAsync(Anthropic, default)))?.Reveal();
        Assert.Contains(key, new[] { KeyA, KeyB });
        Assert.Equal(key![^4..], record!.Hint);
    }

    private async Task<(UserId Id, OidcIdentity Identity)> UserAsync()
    {
        await using var scope = database.Services.CreateAsyncScope();
        var identity = OidcIdentity.From(Issuer, "own-ai-" + Guid.NewGuid())!;
        return ((await scope.ServiceProvider.GetRequiredService<IPersonalAccountStore>().EnsureAsync(identity, Guid.NewGuid(), T0, default)).Id, identity);
    }

    private async Task<T> Store<T>(Func<IOwnAiStore, Task<T>> work)
    {
        await using var scope = database.Services.CreateAsyncScope();
        return await work(scope.ServiceProvider.GetRequiredService<IOwnAiStore>());
    }

    private async Task Store(Func<IOwnAiStore, Task> work)
    {
        await using var scope = database.Services.CreateAsyncScope();
        await work(scope.ServiceProvider.GetRequiredService<IOwnAiStore>());
    }

    /// <summary>The real adapter, asked by <paramref name="identity"/> (null: nobody signed in), as a request scope would.</summary>
    private async Task<T> Caller<T>(OidcIdentity? identity, Func<ICallerAiKey, Task<T>> work, ConcurrentQueue<string>? logs = null)
    {
        await using var scope = database.Services.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        using var logging = LoggerFactory.Create(b => b.AddProvider(new CapturingLoggerProvider(logs ?? new ConcurrentQueue<string>())));
        var caller = new PostgresCallerAiKey(new Someone(identity), sp.GetRequiredService<IPersonalAccountStore>(), sp.GetRequiredService<PersonalSession>(),
            sp.GetRequiredService<IDataProtectionProvider>(), logging.CreateLogger<PostgresCallerAiKey>());
        return await work(caller);
    }

    private async Task<string> RowAsync(UserId owner)
    {
        await using var connection = await database.Services.GetRequiredService<NpgsqlDataSource>().OpenConnectionAsync();
        await using var command = new NpgsqlCommand($"SELECT to_jsonb(k)::text FROM personal.ai_key k WHERE owner_id = '{owner.Value}'", connection);
        return (string)(await command.ExecuteScalarAsync())!;
    }

    private async Task<long> CountAsync(string sql)
    {
        await using var connection = await database.Services.GetRequiredService<NpgsqlDataSource>().OpenConnectionAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        return Convert.ToInt64(await command.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture);
    }

    private async Task ExecuteAsSuperuserAsync(string sql)
    {
        await using var connection = await database.Services.GetRequiredService<NpgsqlDataSource>().OpenConnectionAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    private sealed record Someone(OidcIdentity? Identity) : ICurrentUser
    {
        public bool IsAuthenticated => Identity is not null;

        public string? Subject => Identity?.Subject;

        public string? Issuer => Identity?.Issuer;

        public string? Name => null;

        public bool IsAdministrator => false;
    }
}
