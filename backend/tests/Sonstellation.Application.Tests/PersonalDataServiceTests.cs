using System.IO.Compression;
using Sonstellation.Application.Access;
using Sonstellation.Application.Personal;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Access;
using Sonstellation.Domain.Admin;
using Sonstellation.Domain.Personal;

namespace Sonstellation.Application.Tests;

/// <summary>NFR-06 / D-42: export contents, deletion order and repeatability, the administrators' queue behind the role check.</summary>
public sealed class PersonalDataServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 6, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid MyId = Guid.Parse("0193c4b2-0000-7000-8000-0000000000aa");
    private readonly Data _data = new();
    private readonly Deletions _deletions = new();
    private readonly Accounts _accounts = new();
    private readonly FakeAccessStore _list = new();

    [Fact]
    public async Task The_export_has_a_readme_every_table_the_usage_and_each_note_as_markdown()
    {
        _data.Tables =
        [
            new("map", """[{"name":"Mine"}]"""),
            new("note", """[{"target_kind":"Artist","target_id":"07b8e8a3-3d0c-4b63-9a13-e5a10a6a6b0f","body":"loud"},{"target_kind":"ReleaseGroup","target_id":"00000000-0000-0000-0000-000000000001","body":"side two"},{"target_kind":"Relation","target_id":"00000000-0000-0000-0000-000000000002","body":"r"},{"target_kind":"Odd","target_id":"00000000-0000-0000-0000-000000000003","body":"o"}]"""),
        ];
        _deletions.Usage = """[{"kind":"narration"}]""";
        var export = await Service().ExportAsync("user:sub", default);
        Assert.Equal("sonstellation-my-data.zip", export.FileName);
        using var zip = new ZipArchive(new MemoryStream(export.Content));
        Assert.Equal(
            ["README.md", "tables/map.json", "tables/note.json", "ai-usage.json", "access.json", "notes/artist--07b8e8a3-3d0c-4b63-9a13-e5a10a6a6b0f.md",
             "notes/release-group--00000000-0000-0000-0000-000000000001.md", "notes/relation--00000000-0000-0000-0000-000000000002.md",
             "notes/other--00000000-0000-0000-0000-000000000003.md"],
            zip.Entries.Select(e => e.FullName["sonstellation-my-data/".Length..]));
        var readme = new StreamReader(zip.Entries[0].Open()).ReadToEnd();
        Assert.Contains($"account `{MyId}`", readme, StringComparison.Ordinal);
        Assert.Contains("Tables: `map`, `note`.", readme, StringComparison.Ordinal);
        Assert.Contains("2026-12-06 12:00 UTC", readme, StringComparison.Ordinal);
        Assert.Equal("[\n  {\n    \"name\": \"Mine\"\n  }\n]\n", new StreamReader(zip.Entries[1].Open()).ReadToEnd().ReplaceLineEndings("\n"));
        Assert.Equal("loud\n", new StreamReader(zip.Entries[5].Open()).ReadToEnd());
        Assert.Equal("user:sub", _deletions.ExportedBucket);
    }

    /// <summary>NFR-06 with slice 4.9: what the user list holds about the caller — the address they were invited with — is theirs to take along, and nobody else's entry is.</summary>
    [Fact]
    public async Task The_export_holds_the_callers_own_entry_of_the_user_list_and_nobody_elses()
    {
        _list.Add("other@example.org", UserStatus.Active, AccessRole.Administrator, "https://kc.test", "other");
        _list.Add("me@example.org", UserStatus.Active, AccessRole.DataManager, "https://kc.test", "sub");
        _data.Tables = [];

        using var zip = new ZipArchive(new MemoryStream((await Service().ExportAsync("user:sub", default)).Content));

        var access = new StreamReader(zip.Entries.Single(e => e.FullName.EndsWith("/access.json", StringComparison.Ordinal)).Open()).ReadToEnd();
        using var json = System.Text.Json.JsonDocument.Parse(access);
        Assert.Equal(("me@example.org", "data-manager", "active"),
            (json.RootElement.GetProperty("email").GetString(), json.RootElement.GetProperty("role").GetString(), json.RootElement.GetProperty("status").GetString()));
        Assert.DoesNotContain("other@example.org", access, StringComparison.Ordinal);
        Assert.Contains("`access.json`", new StreamReader(zip.Entries[0].Open()).ReadToEnd(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Somebody_who_is_on_no_list_entry_gets_an_empty_one()
    {
        _data.Tables = [];

        using var zip = new ZipArchive(new MemoryStream((await Service().ExportAsync("user:sub", default)).Content));

        Assert.Equal("null\n", new StreamReader(zip.Entries.Single(e => e.FullName.EndsWith("/access.json", StringComparison.Ordinal)).Open()).ReadToEnd());
    }

    [Fact]
    public async Task Without_a_notes_table_there_are_no_note_files()
    {
        _data.Tables = [new("map", "[]")];
        using var zip = new ZipArchive(new MemoryStream((await Service().ExportAsync("user:sub", default)).Content));
        Assert.DoesNotContain(zip.Entries, e => e.FullName.Contains("/notes/", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Deleting_removes_the_data_first_then_queues_the_identity_and_never_creates_an_account()
    {
        await Service().DeleteAsync("user:sub", default);
        Assert.Equal(("https://kc.test", "sub", "user:sub"), (_deletions.Recorded!.Issuer, _deletions.Recorded.Subject, _deletions.RecordedBucket));
        Assert.Null(_data.Deleted);
        Assert.Equal(0, _accounts.Ensured);

        _accounts.Existing = new User(new UserId(MyId), OidcIdentity.From("https://kc.test", "sub")!, Now);
        _deletions.Recorded = null;
        _data.OnDelete = () => Assert.Null(_deletions.Recorded);
        await Service().DeleteAsync("user:sub", default);
        Assert.Equal(new UserId(MyId), _data.Deleted);
        Assert.NotNull(_deletions.Recorded);
        Assert.False(_deletions.RecordedToken.CanBeCanceled);
    }

    [Fact]
    public async Task Signed_out_callers_and_blank_buckets_are_refused()
    {
        await Assert.ThrowsAsync<SignInRequiredException>(() => Service(signedIn: false).DeleteAsync("user:sub", default));
        await Assert.ThrowsAsync<SignInRequiredException>(() => Service(signedIn: false).ExportAsync("user:sub", default));
        await Assert.ThrowsAsync<ArgumentException>(() => Service().DeleteAsync(" ", default));
        await Assert.ThrowsAsync<ArgumentException>(() => Service().ExportAsync("", default));
        Assert.Null(_deletions.Recorded);
    }

    [Fact]
    public async Task Only_administrators_see_and_resolve_the_queue_and_the_audit_names_no_user()
    {
        await Assert.ThrowsAsync<AccessDeniedException>(() => Service().PendingAsync(default));
        await Assert.ThrowsAsync<AccessDeniedException>(() => Service().ResolveAsync(Guid.NewGuid(), default));
        await Assert.ThrowsAsync<AccessDeniedException>(() => Service(signedIn: false, admin: true).PendingAsync(default));
        var pending = new PendingAccountDeletion(Guid.NewGuid(), "https://kc.test", "gone", Now);
        _deletions.Pending = [pending];
        Assert.Equal([pending], await Service(admin: true).PendingAsync(default));
        Assert.False(await Service(admin: true).ResolveAsync(Guid.NewGuid(), default));
        Assert.Null(_deletions.Audit);

        // The person signed in again before the sign-in account went: that new account goes on resolve too.
        _accounts.Existing = new User(new UserId(MyId), OidcIdentity.From("https://kc.test", "gone")!, Now);
        Assert.True(await Service(admin: true).ResolveAsync(pending.Id, default));
        Assert.Equal(new UserId(MyId), _data.Deleted);
        Assert.Equal("gone", _accounts.LastFound!.Subject);
        Assert.Equal((AuditAction.AccountDeletionHandled, "identity-provider-account", "sub"),
            (_deletions.Audit!.Action, _deletions.Audit.Target, _deletions.Audit.Actor.Subject));
        Assert.Null(_deletions.Audit.OldValue);
        Assert.Null(_deletions.Audit.NewValue);
    }

    [Fact]
    public async Task Deleting_takes_the_callers_entry_off_the_user_list_before_any_data_goes()
    {
        var mine = _list.Add("me@example.org", UserStatus.Active, AccessRole.User, "https://kc.test", "sub");
        var other = _list.Add("other@example.org", UserStatus.Active, AccessRole.Administrator, "https://kc.test", "other");
        _accounts.Existing = new User(new UserId(MyId), OidcIdentity.From("https://kc.test", "sub")!, Now);
        _data.OnDelete = () => Assert.DoesNotContain(_list.Entries, e => e.Id == mine.Id);

        await Service().DeleteAsync("user:sub", default);

        Assert.Equal([other.Id], _list.Entries.Select(e => e.Id));
        Assert.Equal(new UserId(MyId), _data.Deleted);
    }

    [Fact]
    public async Task The_last_active_administrator_cannot_delete_their_account_and_nothing_is_deleted()
    {
        _list.Add("me@example.org", UserStatus.Active, AccessRole.Administrator, "https://kc.test", "sub");
        _list.Add("off@example.org", UserStatus.Disabled, AccessRole.Administrator, "https://kc.test", "off");
        _accounts.Existing = new User(new UserId(MyId), OidcIdentity.From("https://kc.test", "sub")!, Now);

        await Assert.ThrowsAsync<LastAdministratorException>(() => Service(admin: true).DeleteAsync("user:sub", default));

        Assert.Equal(2, _list.Entries.Count);
        Assert.Null(_data.Deleted);
        Assert.Null(_deletions.Recorded);
        Assert.DoesNotContain("remove-own", _list.Calls);

        // With a second active administrator the first may leave.
        _list.Add("two@example.org", UserStatus.Active, AccessRole.Administrator, "https://kc.test", "two");
        await Service(admin: true).DeleteAsync("user:sub", default);
        Assert.Equal(new UserId(MyId), _data.Deleted);
    }

    [Fact]
    public async Task A_caller_the_user_list_gives_no_access_reaches_neither_export_nor_delete()
    {
        await Assert.ThrowsAsync<AccessDeniedException>(() => Service(listed: false).ExportAsync("user:sub", default));
        var refused = await Assert.ThrowsAsync<AccessDeniedException>(() => Service(listed: false).DeleteAsync("user:sub", default));
        Assert.True(refused.NoAccess);
        Assert.Equal(0, _accounts.Ensured);
        Assert.Null(_deletions.Recorded);
    }

    private PersonalDataService Service(bool signedIn = true, bool admin = false, bool listed = true)
    {
        var user = new Caller(signedIn, admin);
        var access = TestAccess.Of(user, listed ? admin ? AccessRole.Administrator : AccessRole.User : null);
        var accounts = new PersonalAccountService(_accounts, user, access, new FixedTime(Now), new Ids());
        return new PersonalDataService(accounts, _accounts, _data, _deletions, user, access, _list, new FixedTime(Now), new Ids());
    }

    private sealed record Caller(bool IsAuthenticated, bool IsAdministrator) : ICurrentUser
    {
        public string? Subject => "sub";
        public string? Issuer => "https://kc.test";
        public string? Name => null;
    }

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class Ids : IIdGenerator
    {
        public Guid NewId() => Guid.NewGuid();
    }

    private sealed class Accounts : IPersonalAccountStore
    {
        public User? Existing { get; set; }
        public OidcIdentity? LastFound { get; private set; }
        public int Ensured { get; private set; }

        public Task<User> EnsureAsync(OidcIdentity identity, Guid newId, DateTimeOffset now, CancellationToken cancellationToken)
        {
            Ensured++;
            return Task.FromResult(new User(new UserId(MyId), identity, now));
        }

        public Task<User?> FindAsync(OidcIdentity identity, CancellationToken cancellationToken)
        {
            LastFound = identity;
            return Task.FromResult(Existing);
        }
    }

    private sealed class Data : IPersonalDataStore
    {
        public IReadOnlyList<OwnedTable> Tables { get; set; } = [];
        public UserId? Deleted { get; private set; }
        public Action? OnDelete { get; set; }

        public Task<IReadOnlyList<OwnedTable>> ExportAsync(UserId owner, CancellationToken cancellationToken) => Task.FromResult(Tables);

        public Task<bool> DeleteAccountAsync(UserId owner, CancellationToken cancellationToken)
        {
            OnDelete?.Invoke();
            Deleted = owner;
            return Task.FromResult(true);
        }
    }

    private sealed class Deletions : IAccountDeletionStore
    {
        public OidcIdentity? Recorded { get; set; }
        public CancellationToken RecordedToken { get; private set; }
        public string? RecordedBucket { get; private set; }
        public string? ExportedBucket { get; private set; }
        public string Usage { get; set; } = "[]";
        public IReadOnlyList<PendingAccountDeletion> Pending { get; set; } = [];
        public AuditEntry? Audit { get; private set; }

        public Task RecordAsync(OidcIdentity identity, string usageBucket, Guid newId, DateTimeOffset at, CancellationToken cancellationToken)
        {
            (Recorded, RecordedBucket, RecordedToken) = (identity, usageBucket, cancellationToken);
            return Task.CompletedTask;
        }

        public Task<PendingAccountDeletion?> GetAsync(Guid id, CancellationToken cancellationToken) =>
            Task.FromResult(Pending.FirstOrDefault(p => p.Id == id));

        public Task<IReadOnlyList<PendingAccountDeletion>> ListPendingAsync(CancellationToken cancellationToken) => Task.FromResult(Pending);

        public Task<bool> ResolveAsync(Guid id, AuditEntry audit, CancellationToken cancellationToken)
        {
            Audit = audit;
            return Task.FromResult(true);
        }

        public Task<string> ExportUsageAsync(string usageBucket, CancellationToken cancellationToken)
        {
            ExportedBucket = usageBucket;
            return Task.FromResult(Usage);
        }
    }
}
