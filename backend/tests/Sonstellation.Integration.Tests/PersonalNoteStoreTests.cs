using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Common;
using Sonstellation.Domain.Personal;
using Sonstellation.Infrastructure.Personal;

namespace Sonstellation.Integration.Tests;

/// <summary>FR-092 / D-41 on PostgreSQL: one note per owner and target, versions and history, owner isolation and the shared-map read.</summary>
public sealed class PersonalNoteStoreTests(PersonalDatabase database) : IClassFixture<PersonalDatabase>
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 6, 10, 0, 0, TimeSpan.Zero);
    private static readonly EntityRef KingsX = new(EntityKind.Artist, Guid.Parse("c8f5272e-8a94-4807-9099-70181e92fc46"));
    private static readonly EntityRef Melvins = new(EntityKind.Artist, Guid.Parse("9ccfbc94-a4f4-42f7-b6f5-d903ab77cccb"));
    private static readonly EntityRef Relation = new(EntityKind.Relation, Guid.Parse("11111111-2222-3333-4444-555555555555"));

    [Fact]
    public async Task Create_update_and_a_stale_version_follow_note_v1_with_a_history_row_per_save()
    {
        var me = await UserAsync();
        var created = await Notes(s => s.SaveNoteAsync(me, KingsX, "first", null, Guid.NewGuid(), T0, default));
        Assert.Equal((NoteWriteOutcome.Done, 1), (created.Outcome, created.Note!.Version));
        Assert.Equal(NoteWriteOutcome.Conflict, (await Notes(s => s.SaveNoteAsync(me, KingsX, "again", null, Guid.NewGuid(), T0, default))).Outcome);

        var second = await Notes(s => s.SaveNoteAsync(me, KingsX, "second", 1, Guid.NewGuid(), T0.AddMinutes(1), default));
        Assert.Equal((NoteWriteOutcome.Done, 2, "second", created.Note.Id), (second.Outcome, second.Note!.Version, second.Note.Body, second.Note.Id));
        Assert.Equal(NoteWriteOutcome.Conflict, (await Notes(s => s.SaveNoteAsync(me, KingsX, "stale", 1, Guid.NewGuid(), T0, default))).Outcome);
        Assert.Equal(NoteWriteOutcome.NotFound, (await Notes(s => s.SaveNoteAsync(me, Melvins, "none yet", 1, Guid.NewGuid(), T0, default))).Outcome);

        var history = await Notes(s => s.GetHistoryAsync(me, KingsX, 50, default));
        Assert.Equal([(2, "second"), (1, "first")], history.Select(h => (h.Version, h.Body)));
        Assert.Equal("second", (await Notes(s => s.GetNoteAsync(me, KingsX, default)))!.Body);
    }

    [Fact]
    public async Task Only_the_newest_kept_versions_stay_in_the_history()
    {
        var me = await UserAsync();
        var target = new EntityRef(EntityKind.ReleaseGroup, Guid.NewGuid());
        await Notes(s => s.SaveNoteAsync(me, target, "v1", null, Guid.NewGuid(), T0, default));
        for (var v = 1; v <= NoteRules.KeptVersions + 4; v++)
        {
            var version = v;
            Assert.Equal(NoteWriteOutcome.Done, (await Notes(s => s.SaveNoteAsync(me, target, "v" + (version + 1), version, Guid.NewGuid(), T0, default))).Outcome);
        }

        var history = await Notes(s => s.GetHistoryAsync(me, target, 500, default));
        Assert.Equal(NoteRules.KeptVersions, history.Count);
        Assert.Equal((NoteRules.KeptVersions + 5, NoteRules.KeptVersions + 5 - NoteRules.KeptVersions + 1), (history[0].Version, history[^1].Version));
    }

    [Fact]
    public async Task Concurrent_first_saves_give_one_note_and_conflicts()
    {
        var me = await UserAsync();
        var writes = await Task.WhenAll(Enumerable.Range(0, 8).Select(i => Notes(s => s.SaveNoteAsync(me, Relation, "v" + i, null, Guid.NewGuid(), T0, default))));
        Assert.Equal(1, writes.Count(w => w.Outcome == NoteWriteOutcome.Done));
        Assert.Equal(7, writes.Count(w => w.Outcome == NoteWriteOutcome.Conflict));
        Assert.Single(await Notes(s => s.GetHistoryAsync(me, Relation, 50, default)));
    }

    [Fact]
    public async Task Deleting_needs_the_current_version_and_removes_the_history()
    {
        var me = await UserAsync();
        var note = (await Notes(s => s.SaveNoteAsync(me, KingsX, "x", null, Guid.NewGuid(), T0, default))).Note!;
        Assert.Equal(NoteWriteOutcome.Conflict, await Notes(s => s.DeleteNoteAsync(me, KingsX, 5, default)));
        Assert.Equal(NoteWriteOutcome.Done, await Notes(s => s.DeleteNoteAsync(me, KingsX, 1, default)));
        Assert.Equal(NoteWriteOutcome.NotFound, await Notes(s => s.DeleteNoteAsync(me, KingsX, 1, default)));
        Assert.Empty(await QueryAsync<Guid>($"SELECT note_id FROM personal.note_version WHERE note_id = '{note.Id}'"));
    }

    [Fact]
    public async Task Another_user_sees_and_changes_nothing()
    {
        var me = await UserAsync();
        var other = await UserAsync();
        await Notes(s => s.SaveNoteAsync(me, KingsX, "private", null, Guid.NewGuid(), T0, default));

        Assert.Null(await Notes(s => s.GetNoteAsync(other, KingsX, default)));
        Assert.Empty(await Notes(s => s.GetHistoryAsync(other, KingsX, 50, default)));
        Assert.Empty(await Notes(s => s.GetArtistNotesAsync(other, [KingsX.Id], default)));
        Assert.Equal(NoteWriteOutcome.NotFound, (await Notes(s => s.SaveNoteAsync(other, KingsX, "mine now", 1, Guid.NewGuid(), T0, default))).Outcome);
        Assert.Equal(NoteWriteOutcome.NotFound, await Notes(s => s.DeleteNoteAsync(other, KingsX, 1, default)));
        // Their own note on the same artist is a different note.
        Assert.Equal(NoteWriteOutcome.Done, (await Notes(s => s.SaveNoteAsync(other, KingsX, "theirs", null, Guid.NewGuid(), T0, default))).Outcome);
        Assert.Equal("private", (await Notes(s => s.GetNoteAsync(me, KingsX, default)))!.Body);
    }

    [Fact]
    public async Task A_share_viewer_reads_only_the_map_owners_notes_on_that_maps_artists()
    {
        var me = await UserAsync();
        var other = await UserAsync();
        await Notes(s => s.SaveNoteAsync(me, KingsX, "on the map", null, Guid.NewGuid(), T0, default));
        await Notes(s => s.SaveNoteAsync(me, Melvins, "not on the map", null, Guid.NewGuid(), T0, default));
        await Notes(s => s.SaveNoteAsync(me, new EntityRef(EntityKind.Relation, KingsX.Id), "a relation note", null, Guid.NewGuid(), T0, default));
        await Notes(s => s.SaveNoteAsync(other, KingsX, "someone else's", null, Guid.NewGuid(), T0, default));
        var mapId = Guid.NewGuid();
        var token = ShareToken.From(Guid.NewGuid().ToByteArray());
        await using (var scope = database.Services.CreateAsyncScope())
        {
            var maps = scope.ServiceProvider.GetRequiredService<IPersonalMapStore>();
            await maps.CreateMapAsync(me, mapId, new MapDraft("Shared", null, [KingsX.Id]), T0, default);
            await maps.SetShareTokenAsync(me, mapId, token, T0, default);
        }

        Assert.Equal(new Dictionary<Guid, string> { [KingsX.Id] = "on the map" }, await Notes(s => s.GetSharedArtistNotesAsync(token, default)));
        Assert.Empty(await Notes(s => s.GetSharedArtistNotesAsync(ShareToken.From(Guid.NewGuid().ToByteArray()), default)));

        // Unscoped SQL as the share viewer: no history and no other note is visible.
        await using var check = database.Services.CreateAsyncScope();
        var session = check.ServiceProvider.GetRequiredService<PersonalSession>();
        var (notes, versions) = await session.AsShareViewerAsync(token, async (db, ct) =>
            (await db.Notes.Select(n => n.Body).ToListAsync(ct), await db.NoteVersions.CountAsync(ct)), default);
        Assert.Equal(["on the map"], notes);
        Assert.Equal(0, versions);
    }

    private async Task<UserId> UserAsync()
    {
        await using var scope = database.Services.CreateAsyncScope();
        var identity = OidcIdentity.From("https://keycloak.test/realms/sonstellation", "note-" + Guid.NewGuid())!;
        return (await scope.ServiceProvider.GetRequiredService<IPersonalAccountStore>().EnsureAsync(identity, Guid.NewGuid(), T0, default)).Id;
    }

    private async Task<T> Notes<T>(Func<IPersonalNoteStore, Task<T>> work)
    {
        await using var scope = database.Services.CreateAsyncScope();
        return await work(scope.ServiceProvider.GetRequiredService<IPersonalNoteStore>());
    }

    private async Task<List<T>> QueryAsync<T>(string sql)
    {
        await using var connection = await database.Services.GetRequiredService<NpgsqlDataSource>().OpenConnectionAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync();
        var list = new List<T>();
        while (await reader.ReadAsync()) list.Add(reader.GetFieldValue<T>(0));
        return list;
    }
}
