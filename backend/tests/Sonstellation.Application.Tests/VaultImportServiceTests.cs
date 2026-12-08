using System.IO.Compression;
using System.Text;
using Sonstellation.Application.Personal;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Common;
using Sonstellation.Domain.Personal;

namespace Sonstellation.Application.Tests;

/// <summary>Critical tier (FR-097): the upload guards of <see cref="VaultArchive.Read"/> and every outcome of <see cref="VaultImportService"/>.</summary>
public sealed class VaultImportServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 6, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid MyId = Guid.Parse("0193c4b2-0000-7000-8000-0000000000bb");
    private static readonly Guid A = Guid.Parse("00000000-0000-4000-8000-00000000000a");
    private static readonly Guid B = Guid.Parse("00000000-0000-4000-8000-00000000000b");
    private readonly MemoryNotes _store = new();
    private readonly Catalog _catalog = new();

    // The memory store gives a note the artist's id as its own unless told otherwise, so an exported note carries note_id = artist.
    private static string NoteFile(Guid artist, string note, int? version = null, Guid? noteId = null) =>
        $"---\nmbid: \"{artist}\"\n{(version is { } v ? $"note_version: {v}\nnote_id: \"{noteId ?? artist}\"\n" : "")}---\n\n{ObsidianVault.NoteStart}\n{note}\n{ObsidianVault.NoteEnd}\n";

    private static byte[] Zip(params (string Path, byte[] Content)[] files)
    {
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (path, content) in files)
            {
                using var stream = zip.CreateEntry(path).Open();
                stream.Write(content);
            }
        }

        return buffer.ToArray();
    }

    private static (string, byte[]) Text(string path, string text) => (path, Encoding.UTF8.GetBytes(text));

    [Fact]
    public void Read_refuses_an_upload_that_is_too_big_no_zip_or_has_too_many_entries()
    {
        Assert.Equal("tooLarge", Assert.Throws<VaultArchiveException>(() => VaultArchive.Read(new byte[VaultArchive.MaxUploadBytes + 1])).Code);
        Assert.Equal("notAZip", Assert.Throws<VaultArchiveException>(() => VaultArchive.Read(Encoding.UTF8.GetBytes("plain text"))).Code);
        var many = Enumerable.Range(0, VaultArchive.MaxEntries + 1).Select(i => Text($"f{i}.md", "x")).ToArray();
        Assert.Equal("tooManyFiles", Assert.Throws<VaultArchiveException>(() => VaultArchive.Read(Zip(many))).Code);
        // Unpacked data counted while reading: 129 files just under the per-file cap pass it, not the total.
        var bomb = Enumerable.Range(0, 129).Select(i => (Path: $"b{i}.md", Content: new byte[VaultArchive.MaxEntryBytes])).ToArray();
        Assert.Equal("tooLarge", Assert.Throws<VaultArchiveException>(() => VaultArchive.Read(Zip(bomb))).Code);
        Assert.Throws<ArgumentNullException>(() => VaultArchive.Read(null!));
        Assert.Equal("Vault upload refused: notAZip", new VaultArchiveException("notAZip").Message);
    }

    [Fact]
    public void Archive_errors_of_the_runtime_mean_not_a_zip_and_nothing_else_does()
    {
        Assert.True(VaultArchive.IsUnreadableArchive(new InvalidDataException()));
        Assert.True(VaultArchive.IsUnreadableArchive(new NotSupportedException()));
        Assert.True(VaultArchive.IsUnreadableArchive(new IOException()));
        Assert.False(VaultArchive.IsUnreadableArchive(new InvalidOperationException()));
    }

    [Fact]
    public void Read_skips_folders_and_reports_unsafe_paths_oversized_files_and_non_text()
    {
        var files = VaultArchive.Read(Zip(
            ("vault/", []),
            Text("vault/ok.md", "hello"),
            Text("../evil.md", "x"),
            (new string('a', VaultArchive.MaxEntryBytes + 1) is var big ? ("vault/big.md", Encoding.UTF8.GetBytes(big)) : default),
            ("vault/binary.md", [0xFF, 0xFE, 0xC3])));

        Assert.Equal(
            [("vault/ok.md", "hello", null), ("../evil.md", null, "unsafePath"), ("vault/big.md", null, "tooLarge"), ("vault/binary.md", null, "notText")],
            files.Select(f => (f.Path, f.Content, f.Problem)));
    }

    [Theory]
    [InlineData("vault/note.md", true)]
    [InlineData("note.md", true)]
    [InlineData("/etc/passwd", false)]
    [InlineData("vault/../../x.md", false)]
    [InlineData("vault/./x.md", false)]
    [InlineData("vault//x.md", false)]
    [InlineData("vault\\x.md", false)]
    [InlineData("C:x.md", false)]
    [InlineData("vault/x\u0001.md", false)]
    [InlineData("vault/x‮dm.txt", false)]
    [InlineData("vault/x​.md", false)]
    [InlineData("", false)]
    public void Safe_paths_are_relative_and_plain(string path, bool safe)
    {
        Assert.Equal(safe, VaultArchive.IsSafePath(path));
        Assert.False(VaultArchive.IsSafePath(new string('a', 513)));
        Assert.True(VaultArchive.IsSafePath(new string('a', 512)));
        Assert.Throws<ArgumentNullException>(() => VaultArchive.IsSafePath(null!));
    }

    [Fact]
    public async Task Without_a_signed_in_caller_nothing_is_read()
    {
        await Assert.ThrowsAsync<SignInRequiredException>(() => Service(signedIn: false).ImportAsync(Zip(Text("a.md", NoteFile(A, "x"))), default));
        Assert.Equal(0, _store.Calls);
    }

    [Fact]
    public async Task Files_that_are_no_note_are_ignored_with_their_reason()
    {
        var report = await Service().ImportAsync(Zip(
            ("bin.md", [0xFF]),
            Text("index.md", "x"),
            Text("none.md", "# no frontmatter"),
            Text("version.md", "---\nmbid: \"" + A + "\"\nnote_version: x\n---\n"),
            Text("markers.md", "---\nmbid: \"" + A + "\"\n---\nno markers"),
            Text("id.md", "---\nmbid: \"" + A + "\"\nnote_id: x\n---\n"),
            Text("a.md", NoteFile(A, "")),
            Text("a-again.md", NoteFile(A, "other"))), default);

        Assert.Equal(
            [("notText", (Guid?)null), ("notANote", null), ("noArtistId", null), ("badNoteVersion", null), ("noNoteMarkers", null), ("badNoteId", null), (null, A),
                ("duplicateArtist", A)],
            report.Items.Select(i => (i.Reason, i.Artist)));
        Assert.Equal(VaultItemOutcome.Unchanged, report.Items[6].Outcome);
    }

    [Fact]
    public async Task An_unknown_artist_is_ignored_and_more_than_the_note_cap_is_reported()
    {
        _catalog.Exists = false;
        Assert.Equal("unknownArtist", Assert.Single((await Service().ImportAsync(Zip(Text("a.md", NoteFile(A, "x"))), default)).Items).Reason);

        _catalog.Exists = true;
        var files = Enumerable.Range(1, VaultImportService.MaxNotes + 1)
            .Select(i => Text($"n{i}.md", NoteFile(Guid.Parse($"00000000-0000-4000-8000-{i:D12}"), ""))).ToArray();
        var report = await Service().ImportAsync(Zip(files), default);
        Assert.Equal(VaultImportService.MaxNotes, report.Items.Count(i => i.Outcome == VaultItemOutcome.Unchanged));
        Assert.Equal("tooMany", report.Items[^1].Reason);
    }

    [Fact]
    public async Task A_vault_only_edit_is_applied_against_the_version_read_and_a_new_note_is_created()
    {
        _store.Put(A, "old", 2);
        var report = await Service().ImportAsync(Zip(Text("a.md", NoteFile(A, "new sonstellation&#58;note", 2)), Text("b.md", NoteFile(B, "fresh"))), default);

        Assert.Equal([VaultItemOutcome.Applied, VaultItemOutcome.Applied], report.Items.Select(i => i.Outcome));
        Assert.Equal(("new sonstellation:note", 3), _store.Notes[A]);
        Assert.Equal(("fresh", 1), _store.Notes[B]);
        Assert.Equal([(A, (int?)2, Now), (B, null, Now)], _store.Saves);
    }

    [Fact]
    public async Task Both_changed_is_a_conflict_with_both_texts_and_nothing_is_written()
    {
        _store.Put(A, "changed here", 3, history: [(2, "exported")]);
        var item = Assert.Single((await Service().ImportAsync(Zip(Text("a.md", NoteFile(A, "changed there", 2))), default)).Items);

        Assert.Equal(new VaultImportItem("a.md", VaultItemOutcome.Conflict, A, null, "changed there", "changed here", 3), item);
        Assert.Empty(_store.Saves);
    }

    [Fact]
    public async Task Only_Sonstellation_changed_is_unchanged_and_a_pruned_export_version_is_a_conflict()
    {
        _store.Put(A, "changed here", 3, history: [(2, "exported")]);
        Assert.Equal(VaultItemOutcome.Unchanged, Assert.Single((await Service().ImportAsync(Zip(Text("a.md", NoteFile(A, "exported", 2))), default)).Items).Outcome);
        Assert.Equal(VaultItemOutcome.Conflict, Assert.Single((await Service().ImportAsync(Zip(Text("a.md", NoteFile(A, "exported", 1))), default)).Items).Outcome);
        Assert.Empty(_store.Saves);
    }

    [Fact]
    public async Task A_note_deleted_and_written_again_since_the_export_is_never_overwritten_or_deleted()
    {
        // Security review 3.10 (M2): the new note starts at version 1 again, like the exported one; only its identity tells them apart.
        var rewritten = Guid.Parse("0193c4b2-0000-7000-8000-0000000000ee");
        _store.Put(A, "written again", 1, noteId: rewritten);
        var edited = Assert.Single((await Service().ImportAsync(Zip(Text("a.md", NoteFile(A, "edited", 1))), default)).Items);
        var emptied = Assert.Single((await Service().ImportAsync(Zip(Text("a.md", NoteFile(A, "", 1))), default)).Items);
        var old = Assert.Single((await Service().ImportAsync(Zip(Text("a.md", NoteFile(A, "edited", 1, noteId: null).Replace("note_id", "x_note_id", StringComparison.Ordinal))), default)).Items);

        Assert.Equal([VaultItemOutcome.Conflict, VaultItemOutcome.Conflict, VaultItemOutcome.Conflict], new[] { edited.Outcome, emptied.Outcome, old.Outcome });
        Assert.Equal(("written again", 1), _store.Notes[A]);
        Assert.Empty(_store.Saves);
        Assert.Equal(VaultItemOutcome.Applied,
            Assert.Single((await Service().ImportAsync(Zip(Text("a.md", NoteFile(A, "edited", 1, rewritten))), default)).Items).Outcome);

        // Deleted in Sonstellation since the export: a conflict with no current text, nothing written.
        var gone = Assert.Single((await Service().ImportAsync(Zip(Text("b.md", NoteFile(B, "kept in the vault", 2))), default)).Items);
        Assert.Equal((VaultItemOutcome.Conflict, (string?)null, (int?)null), (gone.Outcome, gone.CurrentText, gone.CurrentVersion));
        Assert.False(_store.Notes.ContainsKey(B));
    }

    [Fact]
    public async Task Long_paths_are_cut_in_the_report()
    {
        var path = new string('p', 600) + ".txt";
        Assert.Equal(VaultImportService.MaxReportedPath, VaultImportService.ReportedPath(path).Length);
        Assert.Equal("short.txt", VaultImportService.ReportedPath("short.txt"));
        Assert.Equal(new string('p', 512), VaultImportService.ReportedPath(new string('p', 512)));
        Assert.EndsWith("…", Assert.Single((await Service().ImportAsync(Zip(Text(path, "x")), default)).Items).Path, StringComparison.Ordinal);
        Assert.Throws<ArgumentNullException>(() => VaultImportService.ReportedPath(null!));
    }

    [Fact]
    public async Task An_emptied_note_is_deleted_and_a_race_with_another_tab_becomes_a_conflict()
    {
        _store.Put(A, "to go", 4);
        Assert.Equal(VaultItemOutcome.Deleted, Assert.Single((await Service().ImportAsync(Zip(Text("a.md", NoteFile(A, "", 4))), default)).Items).Outcome);
        Assert.False(_store.Notes.ContainsKey(A));

        _store.Put(A, "to go", 4);
        _store.ChangeBeforeWrite = ("written meanwhile", 5);
        var deleted = Assert.Single((await Service().ImportAsync(Zip(Text("a.md", NoteFile(A, "", 4))), default)).Items);
        Assert.Equal((VaultItemOutcome.Conflict, "written meanwhile", 5), (deleted.Outcome, deleted.CurrentText, deleted.CurrentVersion));

        _store.Put(A, "to go", 4);
        _store.ChangeBeforeWrite = ("written meanwhile", 5);
        var saved = Assert.Single((await Service().ImportAsync(Zip(Text("a.md", NoteFile(A, "edited", 4))), default)).Items);
        Assert.Equal((VaultItemOutcome.Conflict, "edited", "written meanwhile"), (saved.Outcome, saved.VaultText, saved.CurrentText));
    }

    [Fact]
    public async Task A_note_breaking_note_v1_is_invalid_and_someone_elses_note_counts_as_none()
    {
        var item = Assert.Single((await Service().ImportAsync(Zip(Text("a.md", NoteFile(A, new string('x', NoteRules.MaxBody + 1)))), default)).Items);
        Assert.Equal(VaultItemOutcome.Invalid, item.Outcome);
        Assert.False(string.IsNullOrEmpty(item.Reason));

        _store.Put(A, "theirs", 1);
        _store.Owner = new UserId(Guid.NewGuid());
        Assert.Equal(VaultItemOutcome.Applied, Assert.Single((await Service().ImportAsync(Zip(Text("a.md", NoteFile(A, "mine"))), default)).Items).Outcome);
        Assert.Equal((A, (int?)null, Now), _store.Saves[^1]);
    }

    private VaultImportService Service(bool signedIn = true) =>
        new(new PersonalAccountService(new Accounts(), new Caller(signedIn), TestAccess.Of(new Caller(signedIn)), new FixedTime(Now), new Ids()), _store,
            _catalog, new FixedTime(Now), new Ids());

    private sealed class MemoryNotes : IPersonalNoteStore
    {
        public int Calls { get; private set; }
        public UserId Owner { get; set; } = new(MyId);
        public Dictionary<Guid, (string Body, int Version)> Notes { get; } = [];
        public Dictionary<Guid, Guid> NoteIds { get; } = [];
        public Dictionary<Guid, List<(int Version, string Body)>> History { get; } = [];
        public List<(Guid Artist, int? Expected, DateTimeOffset Now)> Saves { get; } = [];
        public (string Body, int Version)? ChangeBeforeWrite { get; set; }

        public void Put(Guid artist, string body, int version, IEnumerable<(int, string)>? history = null, Guid? noteId = null)
        {
            Notes[artist] = (body, version);
            NoteIds[artist] = noteId ?? artist;
            History[artist] = [.. history ?? [], (version, body)];
        }

        public Task<NoteRecord?> GetNoteAsync(UserId owner, EntityRef target, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(Notes.TryGetValue(target.Id, out var n)
                ? new NoteRecord(NoteIds.GetValueOrDefault(target.Id, target.Id), Owner, target, n.Body, n.Version, Now, Now)
                : null);
        }

        public Task<NoteWrite> SaveNoteAsync(UserId owner, EntityRef target, string body, int? expectedVersion, Guid newId, DateTimeOffset now, CancellationToken cancellationToken)
        {
            Calls++;
            if (Race(target.Id)) return Task.FromResult(new NoteWrite(NoteWriteOutcome.Conflict, null));
            Saves.Add((target.Id, expectedVersion, now));
            var version = (expectedVersion ?? 0) + 1;
            Notes[target.Id] = (body, version);
            return Task.FromResult(new NoteWrite(NoteWriteOutcome.Done, new NoteRecord(newId, owner, target, body, version, now, now)));
        }

        public Task<NoteWriteOutcome> DeleteNoteAsync(UserId owner, EntityRef target, int expectedVersion, CancellationToken cancellationToken)
        {
            Calls++;
            if (Race(target.Id)) return Task.FromResult(NoteWriteOutcome.Conflict);
            Notes.Remove(target.Id);
            NoteIds.Remove(target.Id);
            return Task.FromResult(NoteWriteOutcome.Done);
        }

        public Task<IReadOnlyList<NoteVersion>> GetHistoryAsync(UserId owner, EntityRef target, int limit, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult<IReadOnlyList<NoteVersion>>(
                [.. (History.GetValueOrDefault(target.Id) ?? []).OrderByDescending(h => h.Version).Take(limit).Select(h => new NoteVersion(h.Version, h.Body, Now))]);
        }

        public Task<IReadOnlyDictionary<Guid, string>> GetArtistNotesAsync(UserId owner, IReadOnlyCollection<Guid> artists, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IReadOnlyDictionary<Guid, ArtistNote>> GetArtistNoteRecordsAsync(UserId owner, IReadOnlyCollection<Guid> artists, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IReadOnlyDictionary<Guid, string>> GetSharedArtistNotesAsync(string token, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        private bool Race(Guid artist)
        {
            if (ChangeBeforeWrite is not { } change) return false;
            Notes[artist] = change;
            ChangeBeforeWrite = null;
            return true;
        }
    }

    private sealed record Caller(bool IsAuthenticated) : ICurrentUser
    {
        public string? Subject => "sub";
        public string? Issuer => "https://kc.test";
        public string? Name => null;
    }

    private sealed class Accounts : IPersonalAccountStore
    {
        public Task<User?> FindAsync(OidcIdentity identity, CancellationToken cancellationToken) => Task.FromResult<User?>(null);

        public Task<User> EnsureAsync(OidcIdentity identity, Guid newId, DateTimeOffset now, CancellationToken cancellationToken) =>
            Task.FromResult(new User(new UserId(MyId), identity, now));
    }

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class Ids : IIdGenerator
    {
        public Guid NewId() => Guid.NewGuid();
    }

    private sealed class Catalog : ICatalogLookup
    {
        public bool Exists { get; set; } = true;

        public Task<bool> ExistsAsync(EntityRef entity, CancellationToken cancellationToken) => Task.FromResult(Exists);
    }
}
