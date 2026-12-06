using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Sonstellation.Domain.Personal;

namespace Sonstellation.Integration.Tests;

/// <summary>FR-097 end to end: export → edit in "Obsidian" → import applies exactly the vault's edits; conflicts, ignored files and guards.</summary>
public sealed class VaultImportApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string Melvins = "9ccfbc94-a4f4-42f7-b6f5-d903ab77cccb";
    private const string Nirvana = "5b11f4ce-a62d-471e-81fc-a69a8278c7da";
    private const string KingsX = "c8f5272e-8a94-4807-9099-70181e92fc46";

    [Fact]
    public async Task A_round_trip_applies_the_vaults_edits_reports_conflicts_and_ignores_the_rest()
    {
        var me = TestTokens.User("vault-" + Guid.NewGuid());
        await PutNote(me, Melvins, "Lysol, side one.", null);
        await PutNote(me, Nirvana, "Bleach first.", null);
        var vault = await ExportAsync(me, Melvins, Nirvana, KingsX);

        // Meanwhile in Sonstellation: the Nirvana note changes (version 2).
        await PutNote(me, Nirvana, "Bleach first, then Incesticide.", 1);

        // In Obsidian: Melvins and Nirvana edited, a note written for King's X, a fact line changed, a file renamed, foreign files added.
        var edited = new Dictionary<string, string>();
        foreach (var (path, text) in vault)
        {
            var renamed = path.Contains("melvins", StringComparison.Ordinal) ? path.Replace("melvins", "buzzo-and-friends", StringComparison.Ordinal) : path;
            edited[renamed] = Mbid(text) switch
            {
                Melvins => Note(text, "Lysol, side one. Then Houdini."),
                Nirvana => Note(text, "Bleach first. Edited in Obsidian.").Replace("## Facts", "## Facts I rewrote", StringComparison.Ordinal),
                KingsX => Note(text, "Gretchen."),
                _ => text,
            };
        }

        edited["notes/scratch.txt"] = "not a note";
        edited["../outside.md"] = "---\nmbid: \"" + Melvins + "\"\n---\n";

        var report = await ImportAsync(me, Zip(edited));
        var outcome = report.ToDictionary(i => i.GetProperty("path").GetString()!, i => i.GetProperty("outcome").GetString());
        Assert.Equal("applied", outcome.Single(o => o.Key.Contains("buzzo-and-friends", StringComparison.Ordinal)).Value);
        Assert.Equal("applied", outcome.Single(o => o.Key.Contains("king", StringComparison.Ordinal)).Value);
        Assert.Equal("conflict", outcome.Single(o => o.Key.Contains("nirvana", StringComparison.Ordinal)).Value);
        Assert.Equal("ignored", outcome.Single(o => o.Key.EndsWith("index.md", StringComparison.Ordinal)).Value);
        Assert.Equal("ignored", outcome["notes/scratch.txt"]);
        var outside = report.Single(i => i.GetProperty("path").GetString() == "../outside.md");
        Assert.Equal(("ignored", "unsafePath"), (outside.GetProperty("outcome").GetString(), outside.GetProperty("reason").GetString()));

        var conflict = report.Single(i => i.GetProperty("outcome").GetString() == "conflict");
        Assert.Equal("Bleach first. Edited in Obsidian.", conflict.GetProperty("vaultText").GetString());
        Assert.Equal("Bleach first, then Incesticide.", conflict.GetProperty("currentText").GetString());
        Assert.Equal(2, conflict.GetProperty("currentVersion").GetInt32());

        Assert.Equal(("Lysol, side one. Then Houdini.", 2), await GetNote(me, Melvins));
        Assert.Equal(("Bleach first, then Incesticide.", 2), await GetNote(me, Nirvana));
        Assert.Equal(("Gretchen.", 1), await GetNote(me, KingsX));

        // The same upload again changes nothing more: the applied notes are now the same in both places.
        var again = await ImportAsync(me, Zip(edited));
        Assert.Equal(["conflict", "unchanged", "unchanged"],
            again.Where(i => i.GetProperty("artist").ValueKind == JsonValueKind.String).Select(i => i.GetProperty("outcome").GetString()).Order());
        Assert.Equal(("Lysol, side one. Then Houdini.", 2), await GetNote(me, Melvins));
    }

    [Fact]
    public async Task An_untouched_export_imports_as_unchanged_and_an_emptied_note_is_deleted()
    {
        var me = TestTokens.User("vault-" + Guid.NewGuid());
        await PutNote(me, KingsX, "Out of the silent planet.", null);
        var vault = await ExportAsync(me, KingsX, Melvins);

        var untouched = await ImportAsync(me, Zip(vault));
        Assert.All(untouched.Where(i => i.GetProperty("artist").ValueKind == JsonValueKind.String), i => Assert.Equal("unchanged", i.GetProperty("outcome").GetString()));

        var emptied = vault.ToDictionary(f => f.Key, f => Mbid(f.Value) == KingsX ? Note(f.Value, "") : f.Value);
        var report = await ImportAsync(me, Zip(emptied));
        Assert.Contains(report, i => i.GetProperty("outcome").GetString() == "deleted");
        using var gone = await Send(me, HttpMethod.Get, $"/api/v1/me/notes/artist/{KingsX}");
        Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);
    }

    [Fact]
    public async Task Uploads_that_are_no_vault_are_refused_whole_and_anonymous_callers_are_refused()
    {
        var me = TestTokens.User("vault-" + Guid.NewGuid());
        using (var notZip = await Upload(me, Encoding.UTF8.GetBytes("hello")))
        {
            Assert.Equal(HttpStatusCode.BadRequest, notZip.StatusCode);
            Assert.Equal("notAZip", (await notZip.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        }

        var many = Enumerable.Range(0, 1_001).ToDictionary(i => $"f{i}.md", _ => "x");
        using (var tooMany = await Upload(me, Zip(many)))
        {
            Assert.Equal(HttpStatusCode.BadRequest, tooMany.StatusCode);
            Assert.Equal("tooManyFiles", (await tooMany.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        }

        // A file that unpacks beyond 256 KB is reported, not read (it compresses to almost nothing: a bomb's shape).
        var report = await ImportAsync(me, Zip(new Dictionary<string, string> { ["big.md"] = new('a', 300_000) }));
        Assert.Equal(("ignored", "tooLarge"), (report[0].GetProperty("outcome").GetString(), report[0].GetProperty("reason").GetString()));

        using var anonymous = await Upload(null, Zip(new Dictionary<string, string> { ["a.md"] = "x" }));
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
    }

    [Fact]
    public async Task Imports_have_their_own_window_per_signed_in_user()
    {
        // Security review 3.10 (M1): the window is per user, not per address — the second user is not slowed down by the first.
        await using var limited = factory.WithWebHostBuilder(b => b.UseSetting("RateLimiting:VaultImportPermitPerMinutePerUser", "1"));
        var (first, second) = (TestTokens.User("vault-" + Guid.NewGuid()), TestTokens.User("vault-" + Guid.NewGuid()));
        var zip = Zip(new Dictionary<string, string> { ["a.txt"] = "x" });

        async Task<HttpStatusCode> Status(string token)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, new Uri("/api/v1/me/vault/import", UriKind.Relative));
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            request.Content = new MultipartFormDataContent { { new ByteArrayContent(zip), "vault", "vault.zip" } };
            using var response = await limited.CreateClient().SendAsync(request);
            return response.StatusCode;
        }

        Assert.Equal(HttpStatusCode.OK, await Status(first));
        Assert.Equal(HttpStatusCode.TooManyRequests, await Status(first));
        Assert.Equal(HttpStatusCode.OK, await Status(second));
    }

    private static string Mbid(string text)
    {
        var start = text.IndexOf("mbid: \"", StringComparison.Ordinal);
        return start < 0 ? "" : text.Substring(start + 7, 36);
    }

    private static string Note(string text, string note)
    {
        var start = text.IndexOf(ObsidianVault.NoteStart, StringComparison.Ordinal) + ObsidianVault.NoteStart.Length;
        var end = text.IndexOf(ObsidianVault.NoteEnd, StringComparison.Ordinal);
        return text[..start] + "\n" + (note.Length > 0 ? note + "\n" : "") + text[end..];
    }

    private static byte[] Zip(IReadOnlyDictionary<string, string> files)
    {
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (path, text) in files)
            {
                using var stream = zip.CreateEntry(path).Open();
                stream.Write(Encoding.UTF8.GetBytes(text));
            }
        }

        return buffer.ToArray();
    }

    private async Task<Dictionary<string, string>> ExportAsync(string token, params string[] artists)
    {
        using var created = await Send(token, HttpMethod.Post, "/api/v1/me/maps", new { name = "Round trip", artists });
        var mapId = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        using var export = await Send(token, HttpMethod.Post, $"/api/v1/me/maps/{mapId}/export/obsidian?exportedAt=false");
        Assert.Equal(HttpStatusCode.OK, export.StatusCode);
        using var zip = new ZipArchive(new MemoryStream(await export.Content.ReadAsByteArrayAsync()));
        return zip.Entries.ToDictionary(e => e.FullName, e =>
        {
            using var reader = new StreamReader(e.Open(), Encoding.UTF8);
            return reader.ReadToEnd();
        });
    }

    private async Task<List<JsonElement>> ImportAsync(string token, byte[] zip)
    {
        using var response = await Upload(token, zip);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("vault-import-v1", body.GetProperty("rule").GetString());
        return [.. body.GetProperty("items").EnumerateArray()];
    }

    private async Task<HttpResponseMessage> Upload(string? token, byte[] zip)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri("/api/v1/me/vault/import", UriKind.Relative));
        if (token is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var file = new ByteArrayContent(zip);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/zip");
        request.Content = new MultipartFormDataContent { { file, "vault", "vault.zip" } };
        return await factory.CreateClient().SendAsync(request);
    }

    private async Task PutNote(string token, string artist, string body, int? version)
    {
        using var response = await Send(token, HttpMethod.Put, $"/api/v1/me/notes/artist/{artist}", new { body, version });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private async Task<(string Body, int Version)> GetNote(string token, string artist)
    {
        using var response = await Send(token, HttpMethod.Get, $"/api/v1/me/notes/artist/{artist}");
        var note = await response.Content.ReadFromJsonAsync<JsonElement>();
        return (note.GetProperty("body").GetString()!, note.GetProperty("version").GetInt32());
    }

    private async Task<HttpResponseMessage> Send(string token, HttpMethod method, string path, object? body = null)
    {
        using var request = new HttpRequestMessage(method, new Uri(path, UriKind.Relative));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body is not null) request.Content = JsonContent.Create(body);
        return await factory.CreateClient().SendAsync(request);
    }
}
