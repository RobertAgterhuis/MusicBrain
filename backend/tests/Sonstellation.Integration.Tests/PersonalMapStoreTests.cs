using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Common;
using Sonstellation.Domain.Personal;
using Sonstellation.Infrastructure.Personal;

namespace Sonstellation.Integration.Tests;

/// <summary>FR-091 / D-38 / D-41 on PostgreSQL: trail sessions, owner isolation, share links and retention, all under forced RLS.</summary>
public sealed class PersonalMapStoreTests(PersonalDatabase database) : IClassFixture<PersonalDatabase>
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 6, 10, 0, 0, TimeSpan.Zero);
    private static readonly EntityRef KingsX = Artist("c8f5272e-8a94-4807-9099-70181e92fc46");
    private static readonly EntityRef Kyuss = Artist("07b8e8a3-3d0c-4b63-9a13-e5a10a6a6b0f");
    private static readonly EntityRef Melvins = Artist("2dd3c4d3-87a1-4a6b-a4bb-3e7d8d0fd59d");

    [Fact]
    public async Task Steps_follow_trail_session_v1_a_repeat_is_one_step_and_a_gap_starts_a_new_trail()
    {
        var me = await UserAsync();
        var first = await StepAsync(me, KingsX, T0);
        var repeat = await StepAsync(me, KingsX, T0.AddMinutes(5));
        var second = await StepAsync(me, Kyuss, T0.AddMinutes(10));
        var later = await StepAsync(me, Melvins, T0.AddMinutes(41));

        Assert.Equal((first.Id, 1), (repeat.Id, repeat.StepCount));
        Assert.Equal((first.Id, 2), (second.Id, second.StepCount));
        Assert.NotEqual(first.Id, later.Id);
        var trails = await Store(s => s.ListTrailsAsync(me, 10, default));
        Assert.Equal([later.Id, first.Id], trails.Select(t => t.Id));
        Assert.Equal([KingsX.Id, Kyuss.Id], trails[1].Artists);
    }

    [Fact]
    public async Task Concurrent_steps_of_one_person_land_in_one_trail_with_gapless_ordinals()
    {
        var me = await UserAsync();
        var artists = Enumerable.Range(0, 10).Select(_ => new EntityRef(EntityKind.Artist, Guid.NewGuid())).ToList();
        var heads = await Task.WhenAll(artists.Select(a => StepAsync(me, a, T0)));

        Assert.Single(heads.Select(h => h.Id).Distinct());
        Assert.Equal(10, (await Store(s => s.ListTrailsAsync(me, 10, default))).Single().StepCount);
        Assert.Equal(Enumerable.Range(1, 10).Select(i => (long)i),
            await QueryAsync<long>($"SELECT ordinal FROM personal.trail_step WHERE trail_id = '{heads[0].Id}' ORDER BY ordinal"));
    }

    [Fact]
    public async Task Keeping_a_trail_makes_a_map_once()
    {
        var me = await UserAsync();
        var trail = await StepAsync(me, KingsX, T0);
        await StepAsync(me, Kyuss, T0.AddMinutes(1));
        var draft = new MapDraft("Desert", null, [KingsX.Id, Kyuss.Id]);
        var mapId = await Store(s => s.KeepTrailAsync(me, trail.Id, draft, Guid.NewGuid(), T0, default));
        var again = await Store(s => s.KeepTrailAsync(me, trail.Id, draft, Guid.NewGuid(), T0, default));

        Assert.Equal(mapId, again);
        var map = (await Store(s => s.GetMapAsync(me, mapId!.Value, default)))!;
        Assert.Equal(("Desert", 1), (map.Name, map.Version));
        Assert.Equal([KingsX.Id, Kyuss.Id], map.Artists);
        // A kept trail ends its session: the next step starts a new trail.
        Assert.NotEqual(trail.Id, (await StepAsync(me, Melvins, T0.AddMinutes(2))).Id);
    }

    [Fact]
    public async Task Deleting_a_kept_map_deletes_the_trail_it_came_from_so_retention_never_removes_it_later()
    {
        var me = await UserAsync();
        var trail = await StepAsync(me, KingsX, T0.AddDays(-200));
        var mapId = await Store(s => s.KeepTrailAsync(me, trail.Id, new MapDraft("Old", null, [KingsX.Id]), Guid.NewGuid(), T0, default));
        Assert.True(await Store(s => s.DeleteMapAsync(me, mapId!.Value, default)));
        Assert.Empty(await QueryAsync<Guid>($"SELECT id FROM personal.trail WHERE id = '{trail.Id}'"));
        Assert.Empty(await QueryAsync<Guid>($"SELECT trail_id FROM personal.trail_step WHERE trail_id = '{trail.Id}'"));
    }

    [Fact]
    public async Task Another_user_can_neither_see_nor_change_nor_share_my_trails_and_maps()
    {
        var me = await UserAsync();
        var other = await UserAsync();
        await StepAsync(me, KingsX, T0);
        var mapId = await CreateMapAsync(me, KingsX.Id, Kyuss.Id);

        Assert.Empty(await Store(s => s.ListTrailsAsync(other, 10, default)));
        Assert.Empty(await Store(s => s.ListMapsAsync(other, default)));
        Assert.Null(await Store(s => s.GetMapAsync(other, mapId, default)));
        Assert.Equal(MapUpdateOutcome.NotFound, await Store(s => s.UpdateMapAsync(other, mapId, 1, new MapDraft("Mine now", null, []), T0, default)));
        Assert.False(await Store(s => s.SetShareTokenAsync(other, mapId, ShareToken.From(new byte[16]), T0, default)));
        Assert.False(await Store(s => s.DeleteMapAsync(other, mapId, default)));
        Assert.Equal("Map", (await Store(s => s.GetMapAsync(me, mapId, default)))!.Name);
    }

    [Fact]
    public async Task A_stale_version_is_a_conflict_and_an_update_replaces_name_and_artists()
    {
        var me = await UserAsync();
        var mapId = await CreateMapAsync(me, KingsX.Id, Kyuss.Id);
        Assert.Equal(MapUpdateOutcome.Updated, await Store(s => s.UpdateMapAsync(me, mapId, 1, new MapDraft("Renamed", "d", [Melvins.Id, KingsX.Id]), T0, default)));
        Assert.Equal(MapUpdateOutcome.Conflict, await Store(s => s.UpdateMapAsync(me, mapId, 1, new MapDraft("Stale", null, []), T0, default)));
        var map = (await Store(s => s.GetMapAsync(me, mapId, default)))!;
        Assert.Equal(("Renamed", "d", 2), (map.Name, map.Description, map.Version));
        Assert.Equal([Melvins.Id, KingsX.Id], map.Artists);
    }

    [Fact]
    public async Task A_share_link_shows_exactly_its_map_until_it_is_revoked()
    {
        var me = await UserAsync();
        var shared = await CreateMapAsync(me, KingsX.Id, Kyuss.Id);
        var other = await CreateMapAsync(me, Melvins.Id);
        var token = ShareToken.From(Guid.NewGuid().ToByteArray());
        Assert.True(await Store(s => s.SetShareTokenAsync(me, shared, token, T0, default)));

        var seen = (await Store(s => s.GetSharedMapAsync(token, default)))!;
        Assert.Equal(shared, seen.Id);
        Assert.Equal([KingsX.Id, Kyuss.Id], seen.Artists);
        Assert.Null(await Store(s => s.GetSharedMapAsync(ShareToken.From(Guid.NewGuid().ToByteArray()), default)));

        // Deliberately unscoped SQL as a share viewer: only the shared map and its nodes exist.
        await using (var scope = database.Services.CreateAsyncScope())
        {
            var session = scope.ServiceProvider.GetRequiredService<PersonalSession>();
            var (maps, nodes, trails) = await session.AsShareViewerAsync(token, async (db, ct) =>
                (await db.Maps.Select(m => m.Id).ToListAsync(ct), await db.MapNodes.Select(n => n.MapId).Distinct().ToListAsync(ct), await db.Trails.CountAsync(ct)), default);
            Assert.Equal([shared], maps);
            Assert.Equal([shared], nodes);
            Assert.Equal(0, trails);
            Assert.DoesNotContain(other, maps);
        }

        Assert.True(await Store(s => s.SetShareTokenAsync(me, shared, null, T0, default)));
        Assert.Null(await Store(s => s.GetSharedMapAsync(token, default)));
    }

    [Fact]
    public async Task Retention_deletes_exactly_the_unkept_trails_older_than_the_cut_off_of_every_user_d38()
    {
        var a = await UserAsync();
        var b = await UserAsync();
        var old = T0.AddDays(-200);
        var oldA = await StepAsync(a, KingsX, old);
        await StepAsync(a, Kyuss, old.AddMinutes(1));
        var oldB = await StepAsync(b, KingsX, old);
        var keptOld = await StepAsync(b, Melvins, old.AddDays(1));
        await Store(s => s.KeepTrailAsync(b, keptOld.Id, new MapDraft("Kept", null, [Melvins.Id]), Guid.NewGuid(), old, default));
        var recent = await StepAsync(a, Melvins, T0);
        var cutoff = TrailRetention.CutoffAt(T0);

        // Even an unscoped delete under the retention purpose touches only what the policy allows.
        await using (var scope = database.Services.CreateAsyncScope())
        {
            var session = scope.ServiceProvider.GetRequiredService<PersonalSession>();
            var visible = await session.AsTrailRetentionAsync(cutoff, (db, ct) => db.Trails.Select(t => t.Id).ToListAsync(ct), default);
            Assert.Contains(oldA.Id, visible);
            Assert.DoesNotContain(recent.Id, visible);
            Assert.DoesNotContain(keptOld.Id, visible);
        }

        var deleted = await Store(s => s.DeleteExpiredTrailsAsync(cutoff, default));
        Assert.True(deleted >= 2);
        var left = await QueryAsync<Guid>("SELECT id FROM personal.trail");
        Assert.DoesNotContain(oldA.Id, left);
        Assert.DoesNotContain(oldB.Id, left);
        Assert.Contains(keptOld.Id, left);
        Assert.Contains(recent.Id, left);
        Assert.Empty(await QueryAsync<Guid>($"SELECT trail_id FROM personal.trail_step WHERE trail_id IN ('{oldA.Id}', '{oldB.Id}')"));
        Assert.Equal(0, await Store(s => s.DeleteExpiredTrailsAsync(cutoff, default)));
    }

    [Fact]
    public async Task A_node_can_never_hang_under_someone_elses_map()
    {
        var me = await UserAsync();
        var other = await UserAsync();
        var theirs = await CreateMapAsync(other, KingsX.Id);
        await using var scope = database.Services.CreateAsyncScope();
        var session = scope.ServiceProvider.GetRequiredService<PersonalSession>();

        var refused = await Assert.ThrowsAsync<PostgresException>(() => session.AsOwnerAsync(me, (db, ct) => db.Database.ExecuteSqlAsync(
            $"INSERT INTO personal.map_node (map_id, ordinal, owner_id, entity_kind, entity_id) VALUES ({theirs}, 9, {me.Value}, 'Artist', {Kyuss.Id})", ct), default));
        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, refused.SqlState);
    }

    private static EntityRef Artist(string id) => new(EntityKind.Artist, Guid.Parse(id));

    private async Task<UserId> UserAsync()
    {
        await using var scope = database.Services.CreateAsyncScope();
        var identity = OidcIdentity.From("https://keycloak.test/realms/sonstellation", "map-" + Guid.NewGuid())!;
        return (await scope.ServiceProvider.GetRequiredService<IPersonalAccountStore>().EnsureAsync(identity, Guid.NewGuid(), T0, default)).Id;
    }

    private Task<TrailHead> StepAsync(UserId owner, EntityRef entity, DateTimeOffset at) =>
        Store(s => s.RecordStepAsync(owner, entity, "people", null, at, Guid.NewGuid(), default));

    private async Task<Guid> CreateMapAsync(UserId owner, params Guid[] artists)
    {
        var id = Guid.NewGuid();
        await Store(async s =>
        {
            await s.CreateMapAsync(owner, id, new MapDraft("Map", null, artists), T0, default);
            return true;
        });
        return id;
    }

    private async Task<T> Store<T>(Func<IPersonalMapStore, Task<T>> work)
    {
        await using var scope = database.Services.CreateAsyncScope();
        return await work(scope.ServiceProvider.GetRequiredService<IPersonalMapStore>());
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
