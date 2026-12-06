using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Common;
using Sonstellation.Domain.Personal;
using Sonstellation.Infrastructure.Personal;

namespace Sonstellation.Integration.Tests;

/// <summary>FR-093 / FR-094 / D-41 on PostgreSQL: personal links, tags and favourites, owner isolation, bounds and the shared-map read.</summary>
public sealed class PersonalMarkStoreTests(PersonalDatabase database) : IClassFixture<PersonalDatabase>
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 6, 10, 0, 0, TimeSpan.Zero);
    private static readonly Guid A = Guid.Parse("07b8e8a3-3d0c-4b63-9a13-e5a10a6a6b0f");
    private static readonly Guid B = Guid.Parse("9ccfbc94-a4f4-42f7-b6f5-d903ab77cccb");
    private static readonly Guid C = Guid.Parse("c8f5272e-8a94-4807-9099-70181e92fc46");

    [Fact]
    public async Task A_pair_is_linked_once_per_owner_and_the_label_can_change()
    {
        var me = await UserAsync();
        var (outcome, link) = await Marks(s => s.CreateLinkAsync(me, Guid.NewGuid(), A, B, "twins", T0, default));
        Assert.Equal(MarkWriteOutcome.Done, outcome);
        Assert.Equal(MarkWriteOutcome.Duplicate, (await Marks(s => s.CreateLinkAsync(me, Guid.NewGuid(), A, B, "again", T0, default))).Outcome);
        Assert.Equal(MarkWriteOutcome.Done, await Marks(s => s.UpdateLinkAsync(me, link!.Id, "kindred", T0.AddMinutes(1), default)));
        Assert.Equal(["kindred"], (await Marks(s => s.GetLinksAsync(me, B, default))).Select(l => l.Label));
        Assert.Empty(await Marks(s => s.GetLinksAsync(me, C, default)));
        Assert.Equal([link!.Id], (await Marks(s => s.GetLinksAmongAsync(me, [A, B, C], default))).Select(l => l.Id));
        Assert.Empty(await Marks(s => s.GetLinksAmongAsync(me, [A, C], default)));
        Assert.Equal(MarkWriteOutcome.Done, await Marks(s => s.DeleteLinkAsync(me, link.Id, default)));
        Assert.Equal(MarkWriteOutcome.NotFound, await Marks(s => s.DeleteLinkAsync(me, link.Id, default)));
    }

    [Fact]
    public async Task Concurrent_creates_of_one_pair_give_one_link()
    {
        var me = await UserAsync();
        var results = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => Marks(s => s.CreateLinkAsync(me, Guid.NewGuid(), A, C, "x", T0, default))));
        Assert.Equal(1, results.Count(r => r.Outcome == MarkWriteOutcome.Done));
        Assert.Equal(5, results.Count(r => r.Outcome == MarkWriteOutcome.Duplicate));
    }

    [Fact]
    public async Task The_link_bound_is_enforced()
    {
        var me = await UserAsync();
        await ExecuteAsync($"""
            INSERT INTO personal.personal_link (id, owner_id, artist_low, artist_high, label, created_at, updated_at)
            SELECT gen_random_uuid(), '{me.Value}', gen_random_uuid(), gen_random_uuid(), 'x', now(), now() FROM generate_series(1, {PersonalLinkRules.MaxPerUser})
            """);
        Assert.Equal(MarkWriteOutcome.LimitReached, (await Marks(s => s.CreateLinkAsync(me, Guid.NewGuid(), A, B, "one too many", T0, default))).Outcome);
    }

    [Fact]
    public async Task Another_user_sees_and_changes_none_of_my_links_tags_or_favourites()
    {
        var me = await UserAsync();
        var other = await UserAsync();
        var (_, link) = await Marks(s => s.CreateLinkAsync(me, Guid.NewGuid(), A, B, "private", T0, default));
        await Marks(s => s.SetMarksAsync(me, A, true, ["Desert"], Guid.NewGuid, T0, default));

        Assert.Empty(await Marks(s => s.GetLinksAsync(other, A, default)));
        Assert.Equal(MarkWriteOutcome.NotFound, await Marks(s => s.UpdateLinkAsync(other, link!.Id, "mine", T0, default)));
        Assert.Equal(MarkWriteOutcome.NotFound, await Marks(s => s.DeleteLinkAsync(other, link!.Id, default)));
        Assert.Equal(new ArtistMarks(false, []).Favourite, (await Marks(s => s.GetMarksAsync(other, A, default))).Favourite);
        Assert.Empty((await Marks(s => s.GetMarksAsync(other, A, default))).Tags);
        Assert.Empty(await Marks(s => s.GetTagsAsync(other, default)));
        // The same pair is a different link for someone else.
        Assert.Equal(MarkWriteOutcome.Done, (await Marks(s => s.CreateLinkAsync(other, Guid.NewGuid(), A, B, "theirs", T0, default))).Outcome);
        Assert.Equal(["private"], (await Marks(s => s.GetLinksAsync(me, A, default))).Select(l => l.Label));
    }

    [Fact]
    public async Task Tags_are_reused_case_insensitively_counted_and_removed_once_unused()
    {
        var me = await UserAsync();
        Assert.Equal(MarkWriteOutcome.Done, await Marks(s => s.SetMarksAsync(me, A, true, ["Desert rock", "live"], Guid.NewGuid, T0, default)));
        Assert.Equal(MarkWriteOutcome.Done, await Marks(s => s.SetMarksAsync(me, B, false, ["desert ROCK"], Guid.NewGuid, T0, default)));
        Assert.Equal([("Desert rock", 2), ("live", 1)], (await Marks(s => s.GetTagsAsync(me, default))).Select(t => (t.Name, t.Count)));

        var marks = await Marks(s => s.GetMarksAmongAsync(me, [A, B, C], default));
        Assert.True(marks[A].Favourite);
        Assert.Equal(["Desert rock", "live"], marks[A].Tags);
        Assert.False(marks[B].Favourite);
        Assert.Equal(["Desert rock"], marks[B].Tags);
        Assert.False(marks.ContainsKey(C));

        Assert.Equal(MarkWriteOutcome.Done, await Marks(s => s.SetMarksAsync(me, A, false, ["Desert rock"], Guid.NewGuid, T0, default)));
        Assert.Equal([("Desert rock", 2)], (await Marks(s => s.GetTagsAsync(me, default))).Select(t => (t.Name, t.Count)));
        Assert.False((await Marks(s => s.GetMarksAsync(me, A, default))).Favourite);
        Assert.Equal(MarkWriteOutcome.Done, await Marks(s => s.SetMarksAsync(me, A, false, [], Guid.NewGuid, T0, default)));
        Assert.Equal(MarkWriteOutcome.Done, await Marks(s => s.SetMarksAsync(me, B, false, [], Guid.NewGuid, T0, default)));
        Assert.Empty(await Marks(s => s.GetTagsAsync(me, default)));
    }

    [Fact]
    public async Task The_tag_bound_is_enforced_before_anything_changes()
    {
        var me = await UserAsync();
        await ExecuteAsync($"""
            INSERT INTO personal.tag (id, owner_id, name, key)
            SELECT gen_random_uuid(), '{me.Value}', 't' || g, 't' || g FROM generate_series(1, {TagRules.MaxPerUser}) g
            """);
        Assert.Equal(MarkWriteOutcome.LimitReached, await Marks(s => s.SetMarksAsync(me, A, true, ["new tag"], Guid.NewGuid, T0, default)));
        Assert.False((await Marks(s => s.GetMarksAsync(me, A, default))).Favourite);
        // An existing tag can still be used.
        Assert.Equal(MarkWriteOutcome.Done, await Marks(s => s.SetMarksAsync(me, A, true, ["T1"], Guid.NewGuid, T0, default)));
        Assert.Equal(["t1"], (await Marks(s => s.GetMarksAsync(me, A, default))).Tags);
    }

    [Fact]
    public async Task The_tagged_artist_bound_is_enforced_for_new_artists_only()
    {
        var me = await UserAsync();
        Assert.Equal(MarkWriteOutcome.Done, await Marks(s => s.SetMarksAsync(me, A, false, ["kept"], Guid.NewGuid, T0, default)));
        await ExecuteAsync($"""
            INSERT INTO personal.artist_tag (tag_id, artist_id, owner_id)
            SELECT t.id, gen_random_uuid(), t.owner_id FROM personal.tag t, generate_series(1, {TagRules.MaxTaggedArtists - 1})
            WHERE t.owner_id = '{me.Value}'
            """);
        Assert.Equal(MarkWriteOutcome.LimitReached, await Marks(s => s.SetMarksAsync(me, B, false, ["kept"], Guid.NewGuid, T0, default)));
        Assert.Equal(MarkWriteOutcome.Done, await Marks(s => s.SetMarksAsync(me, A, true, ["kept", "more"], Guid.NewGuid, T0, default)));
        Assert.Equal(MarkWriteOutcome.Done, await Marks(s => s.SetMarksAsync(me, B, true, [], Guid.NewGuid, T0, default)));
    }

    [Fact]
    public async Task A_share_viewer_reads_only_the_map_owners_links_with_both_ends_on_that_map()
    {
        var me = await UserAsync();
        var other = await UserAsync();
        await Marks(s => s.CreateLinkAsync(me, Guid.NewGuid(), A, B, "on the map", T0, default));
        await Marks(s => s.CreateLinkAsync(me, Guid.NewGuid(), A, C, "one end off the map", T0, default));
        await Marks(s => s.CreateLinkAsync(other, Guid.NewGuid(), A, B, "someone else's", T0, default));
        await Marks(s => s.SetMarksAsync(me, A, true, ["private tag"], Guid.NewGuid, T0, default));
        var token = ShareToken.From(Guid.NewGuid().ToByteArray());
        await using (var scope = database.Services.CreateAsyncScope())
        {
            var maps = scope.ServiceProvider.GetRequiredService<IPersonalMapStore>();
            var mapId = Guid.NewGuid();
            await maps.CreateMapAsync(me, mapId, new MapDraft("Shared", null, [A, B]), T0, default);
            await maps.SetShareTokenAsync(me, mapId, token, T0, default);
        }

        Assert.Equal(["on the map"], (await Marks(s => s.GetSharedLinksAsync(token, default))).Select(l => l.Label));
        Assert.Empty(await Marks(s => s.GetSharedLinksAsync(ShareToken.From(Guid.NewGuid().ToByteArray()), default)));

        // Unscoped SQL as the share viewer: no tags, artist tags or favourites are visible.
        await using var check = database.Services.CreateAsyncScope();
        var session = check.ServiceProvider.GetRequiredService<PersonalSession>();
        var counts = await session.AsShareViewerAsync(token, async (db, ct) =>
            (await db.Tags.CountAsync(ct), await db.ArtistTags.CountAsync(ct), await db.Favourites.CountAsync(ct), await db.PersonalLinks.CountAsync(ct)), default);
        Assert.Equal((0, 0, 0, 1), counts);
    }

    private async Task<UserId> UserAsync()
    {
        await using var scope = database.Services.CreateAsyncScope();
        var identity = OidcIdentity.From("https://keycloak.test/realms/sonstellation", "mark-" + Guid.NewGuid())!;
        return (await scope.ServiceProvider.GetRequiredService<IPersonalAccountStore>().EnsureAsync(identity, Guid.NewGuid(), T0, default)).Id;
    }

    private async Task<T> Marks<T>(Func<IPersonalMarkStore, Task<T>> work)
    {
        await using var scope = database.Services.CreateAsyncScope();
        return await work(scope.ServiceProvider.GetRequiredService<IPersonalMarkStore>());
    }

    private async Task ExecuteAsync(string sql)
    {
        await using var connection = await database.Services.GetRequiredService<NpgsqlDataSource>().OpenConnectionAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }
}
