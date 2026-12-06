using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Catalog;
using Sonstellation.Domain.Narration;
using Sonstellation.Domain.Personal;
using Sonstellation.Infrastructure.Personal;

namespace Sonstellation.Integration.Tests;

/// <summary>FR-111 / ADR 0011 §5 on PostgreSQL: consent rows as the record of consent, revocation deleting personal narrations, owner isolation.</summary>
public sealed class PersonalConsentStoreTests(PersonalDatabase database) : IClassFixture<PersonalDatabase>
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 6, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task A_grant_is_idempotent_a_revocation_stamps_it_and_a_new_grant_keeps_the_history()
    {
        var me = await UserAsync();
        Assert.Empty(await Consents(s => s.GetAsync(me, default)));

        var first = await Consents(s => s.GrantAsync(me, ConsentScope.Notes, Guid.NewGuid(), T0, default));
        var again = await Consents(s => s.GrantAsync(me, ConsentScope.Notes, Guid.NewGuid(), T0.AddMinutes(1), default));
        Assert.Equal(first, again);
        Assert.Equal(T0, first.Consent.GrantedAt);

        Assert.True(await Consents(s => s.RevokeAsync(me, ConsentScope.Notes, T0.AddMinutes(2), default)));
        Assert.False(await Consents(s => s.RevokeAsync(me, ConsentScope.Notes, T0.AddMinutes(3), default)));
        var revoked = Assert.Single(await Consents(s => s.GetAsync(me, default)));
        Assert.Equal((first.Id, T0.AddMinutes(2)), (revoked.Id, revoked.Consent.RevokedAt));

        var regranted = await Consents(s => s.GrantAsync(me, ConsentScope.Notes, Guid.NewGuid(), T0.AddMinutes(4), default));
        Assert.NotEqual(first.Id, regranted.Id);
        Assert.Equal(regranted, Assert.Single(await Consents(s => s.GetAsync(me, default))));
        Assert.Equal(2, await CountAsync($"SELECT count(*) FROM personal.ai_consent WHERE owner_id = '{me.Value}'"));
    }

    [Fact]
    public async Task Scopes_are_separate_and_another_user_sees_none_of_mine()
    {
        var me = await UserAsync();
        var other = await UserAsync();
        await Consents(s => s.GrantAsync(me, ConsentScope.PersonalLinks, Guid.NewGuid(), T0, default));

        Assert.Equal([ConsentScope.PersonalLinks], (await Consents(s => s.GetAsync(me, default))).Select(c => c.Scope));
        Assert.Empty(await Consents(s => s.GetAsync(other, default)));
        Assert.False(await Consents(s => s.RevokeAsync(other, ConsentScope.PersonalLinks, T0, default)));
        Assert.Null((await Consents(s => s.GetAsync(me, default)))[0].Consent.RevokedAt);
    }

    [Fact]
    public async Task Concurrent_grants_leave_one_active_consent()
    {
        var me = await UserAsync();
        var results = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => Consents(s => s.GrantAsync(me, ConsentScope.Notes, Guid.NewGuid(), T0, default))));
        Assert.Single(results.Select(r => r.Id).Distinct());
        Assert.Equal(1, await CountAsync($"SELECT count(*) FROM personal.ai_consent WHERE owner_id = '{me.Value}'"));
    }

    [Fact]
    public async Task A_revocation_deletes_the_owners_personal_narrations_and_no_one_elses()
    {
        var me = await UserAsync();
        var other = await UserAsync();
        var mine = await Consents(s => s.GrantAsync(me, ConsentScope.Notes, Guid.NewGuid(), T0, default));
        var theirs = await Consents(s => s.GrantAsync(other, ConsentScope.Notes, Guid.NewGuid(), T0, default));
        var key = new NarrationCacheKey(new string('a', 64));
        await Narrations(s => s.SaveAsync(me, Narration(key), [mine.Id], default));
        await Narrations(s => s.SaveAsync(other, Narration(key), [theirs.Id], default));
        Assert.NotNull(await Narrations(s => s.FindAsync(me, key, default)));
        // Isolation: the same key is a different row per owner.
        Assert.NotEqual((await Narrations(s => s.FindAsync(me, key, default)))!.Id, (await Narrations(s => s.FindAsync(other, key, default)))!.Id);

        await Consents(s => s.RevokeAsync(me, ConsentScope.Notes, T0.AddMinutes(1), default));

        Assert.Null(await Narrations(s => s.FindAsync(me, key, default)));
        Assert.NotNull(await Narrations(s => s.FindAsync(other, key, default)));
    }

    [Fact]
    public async Task A_narration_made_under_a_consent_revoked_meanwhile_is_not_kept()
    {
        var me = await UserAsync();
        var consent = await Consents(s => s.GrantAsync(me, ConsentScope.Notes, Guid.NewGuid(), T0, default));
        await Consents(s => s.RevokeAsync(me, ConsentScope.Notes, T0.AddMinutes(1), default));
        var key = new NarrationCacheKey(new string('b', 64));

        await Narrations(s => s.SaveAsync(me, Narration(key), [consent.Id], default));

        Assert.Null(await Narrations(s => s.FindAsync(me, key, default)));
    }

    [Fact]
    public async Task The_personal_role_cannot_rewrite_when_a_consent_was_given_nor_a_stored_narration()
    {
        var me = await UserAsync();
        await Consents(s => s.GrantAsync(me, ConsentScope.Notes, Guid.NewGuid(), T0, default));
        await using var scope = database.Services.CreateAsyncScope();
        var session = scope.ServiceProvider.GetRequiredService<PersonalSession>();

        var consent = await Assert.ThrowsAsync<PostgresException>(() => session.AsOwnerAsync(me, async (db, ct) =>
            await db.Database.ExecuteSqlRawAsync("UPDATE personal.ai_consent SET granted_at = now()", ct), default));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, consent.SqlState);
        var narration = await Assert.ThrowsAsync<PostgresException>(() => session.AsOwnerAsync(me, async (db, ct) =>
            await db.Database.ExecuteSqlRawAsync("UPDATE personal.narration SET segments = '[]'", ct), default));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, narration.SqlState);
    }

    [Fact]
    public async Task The_record_of_consent_cannot_be_undone_moved_or_deleted_by_the_personal_role()
    {
        var me = await UserAsync();
        await Consents(s => s.GrantAsync(me, ConsentScope.Notes, Guid.NewGuid(), T0, default));
        await Consents(s => s.RevokeAsync(me, ConsentScope.Notes, T0.AddMinutes(1), default));
        await using var scope = database.Services.CreateAsyncScope();
        var session = scope.ServiceProvider.GetRequiredService<PersonalSession>();

        foreach (var sql in new[]
        {
            "UPDATE personal.ai_consent SET revoked_at = NULL",
            "UPDATE personal.ai_consent SET revoked_at = revoked_at + interval '1 day'",
        })
        {
            var e = await Assert.ThrowsAsync<PostgresException>(() => session.AsOwnerAsync(me, async (db, ct) => await db.Database.ExecuteSqlRawAsync(sql, ct), default));
            Assert.Equal(PostgresErrorCodes.CheckViolation, e.SqlState);
        }

        var delete = await Assert.ThrowsAsync<PostgresException>(() => session.AsOwnerAsync(me, async (db, ct) =>
            await db.Database.ExecuteSqlRawAsync("DELETE FROM personal.ai_consent", ct), default));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, delete.SqlState);
    }

    [Fact]
    public async Task Changing_a_note_or_a_personal_link_forgets_the_owners_personal_narrations()
    {
        var me = await UserAsync();
        var consent = await Consents(s => s.GrantAsync(me, ConsentScope.Notes, Guid.NewGuid(), T0, default));
        var artist = new Sonstellation.Domain.Common.EntityRef(Sonstellation.Domain.Common.EntityKind.Artist, Guid.NewGuid());
        var key = new NarrationCacheKey(new string('f', 64));
        await using var scope = database.Services.CreateAsyncScope();
        var notes = scope.ServiceProvider.GetRequiredService<IPersonalNoteStore>();
        var marks = scope.ServiceProvider.GetRequiredService<IPersonalMarkStore>();

        var note = await notes.SaveNoteAsync(me, artist, "first", null, Guid.NewGuid(), T0, default);
        await Narrations(s => s.SaveAsync(me, Narration(key), [consent.Id], default));
        Assert.NotNull(await Narrations(s => s.FindAsync(me, key, default)));
        await notes.SaveNoteAsync(me, artist, "second", note.Note!.Version, Guid.NewGuid(), T0, default);
        Assert.Null(await Narrations(s => s.FindAsync(me, key, default)));

        await Narrations(s => s.SaveAsync(me, Narration(key), [consent.Id], default));
        await notes.DeleteNoteAsync(me, artist, note.Note.Version + 1, default);
        Assert.Null(await Narrations(s => s.FindAsync(me, key, default)));

        var (_, link) = await marks.CreateLinkAsync(me, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "kin", T0, default);
        await Narrations(s => s.SaveAsync(me, Narration(key), [consent.Id], default));
        await marks.UpdateLinkAsync(me, link!.Id, "kindred", T0, default);
        Assert.Null(await Narrations(s => s.FindAsync(me, key, default)));
        await Narrations(s => s.SaveAsync(me, Narration(key), [consent.Id], default));
        await marks.DeleteLinkAsync(me, link.Id, default);
        Assert.Null(await Narrations(s => s.FindAsync(me, key, default)));
    }

    private static StoredNarration Narration(NarrationCacheKey key) => new(Guid.NewGuid(), key, "path-personal", "path-1", "anthropic",
        "claude-sonnet-5-5", "narration-personal-v1", "mb-1", "en", new string('c', 64),
        [new NarrationSegment(0, "Alpha and Beta.", [new RelationId(Guid.NewGuid())])], 0, 1.0, 100, 20, 900, T0);

    private async Task<UserId> UserAsync()
    {
        await using var scope = database.Services.CreateAsyncScope();
        var identity = OidcIdentity.From("https://keycloak.test/realms/sonstellation", "consent-" + Guid.NewGuid())!;
        return (await scope.ServiceProvider.GetRequiredService<IPersonalAccountStore>().EnsureAsync(identity, Guid.NewGuid(), T0, default)).Id;
    }

    private async Task<T> Consents<T>(Func<IPersonalConsentStore, Task<T>> work)
    {
        await using var scope = database.Services.CreateAsyncScope();
        return await work(scope.ServiceProvider.GetRequiredService<IPersonalConsentStore>());
    }

    private async Task<T> Narrations<T>(Func<IPersonalNarrationStore, Task<T>> work)
    {
        await using var scope = database.Services.CreateAsyncScope();
        return await work(scope.ServiceProvider.GetRequiredService<IPersonalNarrationStore>());
    }

    private async Task Narrations(Func<IPersonalNarrationStore, Task> work)
    {
        await using var scope = database.Services.CreateAsyncScope();
        await work(scope.ServiceProvider.GetRequiredService<IPersonalNarrationStore>());
    }

    private async Task<long> CountAsync(string sql)
    {
        await using var connection = await database.Services.GetRequiredService<NpgsqlDataSource>().OpenConnectionAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        return (long)(await command.ExecuteScalarAsync())!;
    }
}
