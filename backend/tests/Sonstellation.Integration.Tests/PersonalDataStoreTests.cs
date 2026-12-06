using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Common;
using Sonstellation.Domain.Narration;
using Sonstellation.Domain.Personal;

namespace Sonstellation.Integration.Tests;

/// <summary>
/// NFR-06 on PostgreSQL: the export holds every personal table (a table added later without being exported fails here) with only the owner's
/// rows, and deleting the account leaves no row of that user in any personal table, in one go and repeatably.
/// </summary>
public sealed class PersonalDataStoreTests(PersonalDatabase database) : IClassFixture<PersonalDatabase>
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 6, 10, 0, 0, TimeSpan.Zero);
    private static readonly Guid A = Guid.Parse("07b8e8a3-3d0c-4b63-9a13-e5a10a6a6b0f");
    private static readonly Guid B = Guid.Parse("9ccfbc94-a4f4-42f7-b6f5-d903ab77cccb");

    [Fact]
    public async Task The_export_holds_every_personal_table_with_only_the_owners_rows()
    {
        var me = await FilledUserAsync();
        var other = await FilledUserAsync();
        var tables = await Data(s => s.ExportAsync(me, default));

        Assert.Equal(await PersonalTablesAsync(), tables.Select(t => t.Name));
        foreach (var table in tables)
        {
            using var rows = JsonDocument.Parse(table.RowsJson);
            Assert.True(rows.RootElement.GetArrayLength() > 0, $"{table.Name} has none of my rows: every personal table needs a row in this test");
            Assert.DoesNotContain(other.Value.ToString(), table.RowsJson, StringComparison.Ordinal);
        }

        Assert.Equal(tables.Select(t => t.RowsJson), (await Data(s => s.ExportAsync(me, default))).Select(t => t.RowsJson));
    }

    [Fact]
    public async Task Deleting_the_account_leaves_no_row_of_the_user_in_any_personal_table_and_can_be_repeated()
    {
        var me = await FilledUserAsync();
        var other = await FilledUserAsync();
        Assert.True(await Data(s => s.DeleteAccountAsync(me, default)));
        Assert.False(await Data(s => s.DeleteAccountAsync(me, default)));

        foreach (var table in await PersonalTablesAsync())
        {
            Assert.Equal(0, await CountAsync(table, me));
            Assert.True(await CountAsync(table, other) > 0, $"{table}: the other user's rows must stay");
        }
    }

    /// <summary>A user with at least one row in every personal table, written through the stores the API uses.</summary>
    private async Task<UserId> FilledUserAsync()
    {
        await using var scope = database.Services.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var identity = OidcIdentity.From("https://keycloak.test/realms/sonstellation", "data-" + Guid.NewGuid())!;
        var me = (await sp.GetRequiredService<IPersonalAccountStore>().EnsureAsync(identity, Guid.NewGuid(), T0, default)).Id;
        var maps = sp.GetRequiredService<IPersonalMapStore>();
        var head = await maps.RecordStepAsync(me, new EntityRef(EntityKind.Artist, A), "people", null, T0, Guid.NewGuid(), default);
        await maps.KeepTrailAsync(me, head.Id, new MapDraft("Kept", null, [A, B]), Guid.NewGuid(), T0, default);
        await maps.RecordStepAsync(me, new EntityRef(EntityKind.Artist, B), "people", null, T0.AddHours(2), Guid.NewGuid(), default);
        var notes = sp.GetRequiredService<IPersonalNoteStore>();
        var note = await notes.SaveNoteAsync(me, new EntityRef(EntityKind.Artist, A), "first", null, Guid.NewGuid(), T0, default);
        await notes.SaveNoteAsync(me, new EntityRef(EntityKind.Artist, A), "second", note.Note!.Version, Guid.NewGuid(), T0, default);
        var marks = sp.GetRequiredService<IPersonalMarkStore>();
        await marks.CreateLinkAsync(me, Guid.NewGuid(), A, B, "kin", T0, default);
        await marks.SetMarksAsync(me, A, true, ["desert"], Guid.NewGuid, T0, default);
        var consent = await sp.GetRequiredService<IPersonalConsentStore>().GrantAsync(me, ConsentScope.Notes, Guid.NewGuid(), T0, default);
        await sp.GetRequiredService<IPersonalNarrationStore>().SaveAsync(me, new StoredNarration(Guid.NewGuid(), new NarrationCacheKey(new string('d', 64)),
            "path-personal", "path-1", "anthropic", "claude-sonnet-5-5", "narration-personal-v1", "mb-1", "en", new string('e', 64),
            [new NarrationSegment(0, "Alpha and Beta.", [new Sonstellation.Domain.Catalog.RelationId(Guid.NewGuid())])], 0, 1.0, 100, 20, 900, T0),
            [consent.Id], default);
        return me;
    }

    private async Task<T> Data<T>(Func<IPersonalDataStore, Task<T>> work)
    {
        await using var scope = database.Services.CreateAsyncScope();
        return await work(scope.ServiceProvider.GetRequiredService<IPersonalDataStore>());
    }

    private async Task<List<string>> PersonalTablesAsync()
    {
        await using var connection = await database.Services.GetRequiredService<NpgsqlDataSource>().OpenConnectionAsync();
        await using var command = new NpgsqlCommand("""
            SELECT table_name FROM information_schema.tables
            WHERE table_schema = 'personal' AND table_type = 'BASE TABLE' AND table_name <> '__ef_migrations_history' ORDER BY table_name
            """, connection);
        var names = new List<string>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync()) names.Add(reader.GetString(0));
        return names;
    }

    /// <summary>Rows of the user in a table, as the superuser sees them (no row-level security): by owner_id, or id for the account table.</summary>
    private async Task<long> CountAsync(string table, UserId user)
    {
        await using var connection = await database.Services.GetRequiredService<NpgsqlDataSource>().OpenConnectionAsync();
        var column = table == "user_account" ? "id" : "owner_id";
        await using var command = new NpgsqlCommand($"SELECT count(*) FROM personal.\"{table}\" WHERE {column} = @user", connection);
        command.Parameters.AddWithValue("user", user.Value);
        return (long)(await command.ExecuteScalarAsync())!;
    }
}
