using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Admin;
using Sonstellation.Infrastructure.Admin;

namespace Sonstellation.Integration.Tests;

/// <summary>
/// D-57, migration <c>RemoveInstallationAiKey</c> on an installation that had the old state: the stored installation AI keys are deleted
/// (irreversible), the two settings that existed only for them leave the stored settings, and everything else stays as it was.
/// </summary>
[Trait("Category", "Docker")]
public sealed class AdminMigrationTests(CatalogDatabase database) : IClassFixture<CatalogDatabase>
{
    [Fact]
    public async Task The_installation_ai_keys_and_their_settings_are_removed_and_the_rest_is_kept()
    {
        await using var scope = database.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AdminDbContext>();
        var migrator = db.GetInfrastructure().GetRequiredService<IMigrator>();
        await migrator.MigrateAsync("AccountDeletionQueue");
        await ExecuteAsync("""
            INSERT INTO admin.credential (kind, ciphertext, hint, updated_by_subject, updated_by_name, updated_at) VALUES
                ('anthropic', 'CfDJ8-installation-anthropic', 'abcd', 'admin-sub', 'maintainer', now()),
                ('openai-compatible', 'CfDJ8-installation-openai', NULL, 'admin-sub', 'maintainer', now()),
                ('spotify', 'CfDJ8-spotify', 'wxyz', 'admin-sub', 'maintainer', now()),
                ('youtube', 'CfDJ8-youtube', NULL, 'admin-sub', 'maintainer', now());
            INSERT INTO admin.setting (id, value, version, updated_by_subject, updated_by_name, updated_at) VALUES (1,
                '{"provider":"openai-compatible","narrationModel":"llama3.1:8b","queryModel":"claude-haiku-5-5","openAiCompatibleBaseUrl":"http://localhost:11434/v1","monthlyCapEur":12.5,"narrationsPerUserPerDay":7,"queriesPerUserPerDay":3,"providerDpaConfirmed":true,"wikimediaContact":"maintainer@example.org"}',
                4, 'admin-sub', 'maintainer', now());
            INSERT INTO admin.audit (id, at, actor_subject, actor_name, action, target, old_value, new_value)
                VALUES (gen_random_uuid(), now(), 'admin-sub', 'maintainer', 'setting_changed', 'monthlyCapEur', '25.00', '12.50');
            """);

        await migrator.MigrateAsync();

        Assert.Equal(["spotify", "youtube"], await ListAsync("SELECT kind FROM admin.credential ORDER BY kind"));
        var value = (await ListAsync("SELECT value::text FROM admin.setting"))[0];
        Assert.DoesNotContain("monthlyCapEur", value, StringComparison.Ordinal);
        Assert.DoesNotContain("providerDpaConfirmed", value, StringComparison.Ordinal);
        Assert.Equal(["4"], await ListAsync("SELECT version::text FROM admin.setting"));
        Assert.Equal(["monthlyCapEur"], await ListAsync("SELECT target FROM admin.audit")); // history is history
        Assert.Equal(["ix_ai_usage_bucket_month"], await ListAsync(
            "SELECT indexname FROM pg_indexes WHERE schemaname = 'admin' AND tablename = 'ai_usage' AND indexname IN ('ix_ai_usage_month', 'ix_ai_usage_bucket_month')"));

        // What is left reads as today's settings, with the administrator's other choices intact.
        var stored = await scope.ServiceProvider.GetRequiredService<IAdminStore>().GetSettingsAsync(default);
        Assert.NotNull(stored);
        Assert.Equal((AiProvider.OpenAiCompatible, "llama3.1:8b", "http://localhost:11434/v1", 7, 3, "maintainer@example.org", 4),
            (stored.Settings.Provider, stored.Settings.NarrationModel, stored.Settings.OpenAiCompatibleBaseUrl, stored.Settings.NarrationsPerUserPerDay,
                stored.Settings.QueriesPerUserPerDay, stored.Settings.WikimediaContact, stored.Version));

        // Running it on an installation that never had them changes nothing (and it is not run twice: EF records it).
        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
    }

    private async Task ExecuteAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(database.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    private async Task<List<string>> ListAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(database.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync();
        var values = new List<string>();
        while (await reader.ReadAsync()) values.Add(reader.GetString(0));
        return values;
    }
}
