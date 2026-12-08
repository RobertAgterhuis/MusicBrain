using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace Sonstellation.Integration.Tests;

/// <summary>FR-090 / ADR 0004 §5: the personal endpoints need a signed-in user; the first call creates the account (issuer + subject only).</summary>
public sealed class PersonalApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Theory]
    [InlineData("GET", "/api/v1/me")]
    [InlineData("GET", "/api/v1/me/maps")]
    [InlineData("POST", "/api/v1/me/export")]
    [InlineData("DELETE", "/api/v1/me")]
    public async Task Personal_endpoints_refuse_an_anonymous_caller(string method, string path)
    {
        using var response = await Send(null, method, path);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task An_invalid_token_is_refused() =>
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await Send(TestTokens.Create("s", null, [], otherKey: true), "GET", "/api/v1/me")).StatusCode);

    [Fact]
    public async Task The_first_call_creates_the_account_and_the_next_finds_it()
    {
        var subject = "person-" + Guid.NewGuid();
        var first = await MeAsync(TestTokens.User(subject));
        var again = await MeAsync(TestTokens.User(subject));
        var other = await MeAsync(TestTokens.User("other-" + Guid.NewGuid()));

        Assert.Equal(first.GetProperty("id").GetGuid(), again.GetProperty("id").GetGuid());
        Assert.NotEqual(first.GetProperty("id").GetGuid(), other.GetProperty("id").GetGuid());
        Assert.False(first.GetProperty("isAdministrator").GetBoolean());
        // NFR-06: nothing about the person beyond the account id, its creation time and what the user list lets them do (slice 4.9).
        Assert.Equal(["createdAt", "id", "isAdministrator", "rights", "role"], first.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
        Assert.Equal("user", first.GetProperty("role").GetString());
    }

    [Fact]
    public async Task An_administrator_is_told_so()
    {
        var me = await MeAsync(TestTokens.Admin("admin-" + Guid.NewGuid()));
        Assert.True(me.GetProperty("isAdministrator").GetBoolean());
    }

    [Fact]
    public async Task The_account_answer_is_never_cached()
    {
        using var response = await Send(TestTokens.User("cache-" + Guid.NewGuid()), "GET", "/api/v1/me");
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
    }

    private const string Melvins = "9ccfbc94-a4f4-42f7-b6f5-d903ab77cccb";
    private const string Nirvana = "5b11f4ce-a62d-471e-81fc-a69a8278c7da";
    private const string KingsX = "c8f5272e-8a94-4807-9099-70181e92fc46";
    private static readonly string[] ThreeTags = ["Sludge", "sludge", "live"];
    private static readonly string[] BadTags = ["#bad"];
    private const string Unknown = "c3b3f3b0-1d6b-4e6c-9a0a-2b1f6d7e8a9b";

    [Fact]
    public async Task A_trail_is_recorded_kept_as_a_map_shared_read_only_and_revoked_fr091_d41()
    {
        var token = TestTokens.User("trail-" + Guid.NewGuid());
        foreach (var artist in new[] { Melvins, Nirvana, Melvins })
        {
            using var step = await Send(token, "POST", "/api/v1/me/trail/steps", new { artist, lens = "people", year = (int?)null });
            Assert.Equal(HttpStatusCode.OK, step.StatusCode);
        }

        var trails = await JsonAsync(token, "GET", "/api/v1/me/trails");
        var trail = Assert.Single(trails.EnumerateArray());
        Assert.Equal(3, trail.GetProperty("stepCount").GetInt32());
        Assert.Equal([Melvins, Nirvana], trail.GetProperty("artists").EnumerateArray().Select(a => a.GetProperty("mbid").GetString()));

        using var kept = await Send(token, "POST", $"/api/v1/me/trails/{trail.GetProperty("id").GetGuid()}/keep", new { name = "Seattle", description = "" });
        Assert.Equal(HttpStatusCode.Created, kept.StatusCode);
        var mapId = (await kept.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var map = await JsonAsync(token, "GET", $"/api/v1/me/maps/{mapId}");
        Assert.Equal(("Seattle", "private", 1), (map.GetProperty("name").GetString(), map.GetProperty("visibility").GetString(), map.GetProperty("version").GetInt32()));
        Assert.NotEmpty(map.GetProperty("relations").EnumerateArray());
        Assert.All(map.GetProperty("relations").EnumerateArray(), r =>
            Assert.Subset(new HashSet<string?> { Melvins, Nirvana }, new HashSet<string?> { r.GetProperty("from").GetString(), r.GetProperty("to").GetString() }));

        var share = (await JsonAsync(token, "PUT", $"/api/v1/me/maps/{mapId}/share")).GetProperty("token").GetString()!;
        Assert.Equal(share, (await JsonAsync(token, "PUT", $"/api/v1/me/maps/{mapId}/share")).GetProperty("token").GetString());
        using (var anonymous = await Send(null, "GET", $"/api/v1/shared/maps/{share}"))
        {
            Assert.Equal(HttpStatusCode.OK, anonymous.StatusCode);
            Assert.Equal("noindex", anonymous.Headers.GetValues("X-Robots-Tag").Single());
            Assert.Equal("no-referrer", anonymous.Headers.GetValues("Referrer-Policy").Single());
            Assert.Equal("no-store", anonymous.Headers.CacheControl?.ToString());
            var shared = await anonymous.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal("Seattle", shared.GetProperty("name").GetString());
            // Nothing about the owner or the map's private handles.
            Assert.False(shared.TryGetProperty("id", out _));
            Assert.False(shared.TryGetProperty("shareToken", out _));
        }

        using var revoked = await Send(token, "DELETE", $"/api/v1/me/maps/{mapId}/share");
        Assert.Equal(HttpStatusCode.NoContent, revoked.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Send(null, "GET", $"/api/v1/shared/maps/{share}")).StatusCode);
    }

    [Fact]
    public async Task A_maps_playlist_lists_each_services_artist_pages_in_map_order_and_only_for_the_owner()
    {
        var owner = TestTokens.User("listener-" + Guid.NewGuid());
        string[] order = [Nirvana, Melvins, KingsX];
        using var created = await Send(owner, "POST", "/api/v1/me/maps", new { name = "Listen", artists = order });
        var mapId = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        using var response = await Send(owner, "GET", $"/api/v1/me/maps/{mapId}/playlist");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("playlist-v1", body.GetProperty("rule").GetString());
        var providers = body.GetProperty("providers").EnumerateArray().ToList();
        Assert.Equal(["youtube", "spotify", "deezer"], providers.Select(p => p.GetProperty("provider").GetString()));
        var hosts = new Dictionary<string, string> { ["youtube"] = "www.youtube.com", ["spotify"] = "open.spotify.com", ["deezer"] = "www.deezer.com" };
        var anyEntry = false;
        foreach (var provider in providers)
        {
            var entries = provider.GetProperty("entries").EnumerateArray().Select(e => (e.GetProperty("artist").GetString()!, e.GetProperty("url").GetString()!)).ToList();
            var missing = provider.GetProperty("missing").EnumerateArray().Select(m => m.GetString()!).ToList();
            // Entries and missing together are the map's artists, each list keeping the map order.
            Assert.Equal(order.Length, entries.Count + missing.Count);
            Assert.Equal(order.Where(a => entries.Any(e => e.Item1 == a)), entries.Select(e => e.Item1));
            Assert.Equal(order.Where(missing.Contains), missing);
            Assert.All(entries, e => Assert.Equal(hosts[provider.GetProperty("provider").GetString()!], new Uri(e.Item2).Host));
            anyEntry |= entries.Count > 0;
        }

        Assert.True(anyEntry, "the fixture has streaming links for at least one of these artists");
        Assert.Equal(HttpStatusCode.NotFound, (await Send(TestTokens.User("other-" + Guid.NewGuid()), "GET", $"/api/v1/me/maps/{mapId}/playlist")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Send(null, "GET", $"/api/v1/me/maps/{mapId}/playlist")).StatusCode);
    }

    [Fact]
    public async Task Someone_elses_map_is_not_found_and_a_stale_version_is_a_conflict()
    {
        var owner = TestTokens.User("owner-" + Guid.NewGuid());
        var other = TestTokens.User("other-" + Guid.NewGuid());
        using var created = await Send(owner, "POST", "/api/v1/me/maps", new { name = "Mine", artists = new[] { KingsX } });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var mapId = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        Assert.Equal(HttpStatusCode.NotFound, (await Send(other, "GET", $"/api/v1/me/maps/{mapId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Send(other, "PUT", $"/api/v1/me/maps/{mapId}/share")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Send(other, "DELETE", $"/api/v1/me/maps/{mapId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await Send(other, "PUT", $"/api/v1/me/maps/{mapId}", new { name = "Taken", artists = Array.Empty<string>(), version = 1 })).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent,
            (await Send(owner, "PUT", $"/api/v1/me/maps/{mapId}", new { name = "Renamed", artists = new[] { KingsX, Melvins }, version = 1 })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,
            (await Send(owner, "PUT", $"/api/v1/me/maps/{mapId}", new { name = "Stale", artists = new[] { KingsX }, version = 1 })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Send(owner, "DELETE", $"/api/v1/me/maps/{mapId}")).StatusCode);
    }

    [Theory]
    [InlineData("""{"artist":"c8f5272e-8a94-4807-9099-70181e92fc46","lens":"facts"}""", "/api/v1/me/trail/steps", "step")]
    [InlineData("""{"artist":"c3b3f3b0-1d6b-4e6c-9a0a-2b1f6d7e8a9b","lens":"people"}""", "/api/v1/me/trail/steps", "step")]
    [InlineData("""{"name":"","artists":[]}""", "/api/v1/me/maps", "name")]
    [InlineData("""{"name":"M","artists":["c3b3f3b0-1d6b-4e6c-9a0a-2b1f6d7e8a9b"]}""", "/api/v1/me/maps", "artists")]
    public async Task Invalid_input_is_refused_per_field(string json, string path, string field)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(path, UriKind.Relative))
        {
            Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json"),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", TestTokens.User("invalid-" + Guid.NewGuid()));
        using var response = await factory.CreateClient().SendAsync(request);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True((await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errors").TryGetProperty(field, out _));
    }

    [Fact]
    public async Task A_note_is_created_changed_listed_in_history_shown_on_a_shared_map_and_deleted_fr092()
    {
        var token = TestTokens.User("note-" + Guid.NewGuid());
        var path = $"/api/v1/me/notes/artist/{Melvins}";
        Assert.Equal(HttpStatusCode.NotFound, (await Send(token, "GET", path)).StatusCode);

        var created = await JsonBodyAsync(token, "PUT", path, new { body = "Seen live, *1994*", version = (int?)null });
        Assert.Equal(("artist", 1), (created.GetProperty("kind").GetString(), created.GetProperty("version").GetInt32()));
        var changed = await JsonBodyAsync(token, "PUT", path, new { body = "Seen live twice", version = 1 });
        Assert.Equal(2, changed.GetProperty("version").GetInt32());
        Assert.Equal(HttpStatusCode.Conflict, (await Send(token, "PUT", path, new { body = "stale", version = 1 })).StatusCode);
        Assert.Equal(2, (await JsonAsync(token, "GET", path + "/history")).GetArrayLength());

        using var map = await Send(token, "POST", "/api/v1/me/maps", new { name = "Noted", artists = new[] { Melvins, Nirvana } });
        var mapId = (await map.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        var notes = (await JsonAsync(token, "GET", $"/api/v1/me/maps/{mapId}")).GetProperty("notes");
        Assert.Equal("Seen live twice", Assert.Single(notes.EnumerateArray()).GetProperty("body").GetString());
        var share = (await JsonAsync(token, "PUT", $"/api/v1/me/maps/{mapId}/share")).GetProperty("token").GetString();
        using (var shared = await Send(null, "GET", $"/api/v1/shared/maps/{share}"))
        {
            var body = await shared.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal("Seen live twice", Assert.Single(body.GetProperty("notes").EnumerateArray()).GetProperty("body").GetString());
        }

        Assert.Equal(HttpStatusCode.BadRequest, (await Send(token, "DELETE", path)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Send(token, "DELETE", path + "?version=1")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Send(token, "DELETE", path + "?version=2")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Send(token, "GET", path)).StatusCode);
    }

    [Theory]
    [InlineData("artist", Unknown, "{\"body\":\"x\"}", HttpStatusCode.NotFound)]
    [InlineData("label", KingsX, "{\"body\":\"x\"}", HttpStatusCode.NotFound)]
    [InlineData("artist", KingsX, "{\"body\":\" \"}", HttpStatusCode.BadRequest)]
    [InlineData("artist", KingsX, "{\"body\":\"bell\\u0007\"}", HttpStatusCode.BadRequest)]
    public async Task Notes_on_unknown_targets_or_with_invalid_text_are_refused(string kind, string target, string json, HttpStatusCode expected)
    {
        using var request = new HttpRequestMessage(HttpMethod.Put, new Uri($"/api/v1/me/notes/{kind}/{target}", UriKind.Relative))
        {
            Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json"),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", TestTokens.User("note-bad-" + Guid.NewGuid()));
        using var response = await factory.CreateClient().SendAsync(request);
        Assert.Equal(expected, response.StatusCode);
    }

    [Fact]
    public async Task Someone_elses_note_is_not_found()
    {
        var owner = TestTokens.User("note-owner-" + Guid.NewGuid());
        var path = $"/api/v1/me/notes/artist/{KingsX}";
        Assert.Equal(HttpStatusCode.OK, (await Send(owner, "PUT", path, new { body = "mine" })).StatusCode);
        var other = TestTokens.User("note-other-" + Guid.NewGuid());
        Assert.Equal(HttpStatusCode.NotFound, (await Send(other, "GET", path)).StatusCode);
        Assert.Equal(0, (await JsonAsync(other, "GET", path + "/history")).GetArrayLength());
    }

    [Fact]
    public async Task Personal_links_tags_and_favourites_round_trip_and_show_on_maps_fr093_fr094()
    {
        var token = TestTokens.User("marks-" + Guid.NewGuid());
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(token, "GET", "/api/v1/me/links")).StatusCode);
        using var created = await Send(token, "POST", "/api/v1/me/links", new { from = Nirvana, to = Melvins, label = "  roots  " });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var linkId = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.Conflict, (await Send(token, "POST", "/api/v1/me/links", new { from = Melvins, to = Nirvana, label = "again" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(token, "POST", "/api/v1/me/links", new { from = Melvins, to = Melvins, label = "self" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Send(token, "POST", "/api/v1/me/links", new { from = Melvins, to = Unknown, label = "x" })).StatusCode);

        var list = await JsonAsync(token, "GET", $"/api/v1/me/links?artist={Melvins}");
        var only = Assert.Single(list.EnumerateArray());
        Assert.Equal(("roots", Nirvana), (only.GetProperty("label").GetString(), only.GetProperty("other").GetProperty("mbid").GetString()));
        Assert.Equal(HttpStatusCode.NoContent, (await Send(token, "PUT", $"/api/v1/me/links/{linkId}", new { label = "kin" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(token, "PUT", $"/api/v1/me/links/{linkId}", new { label = "" })).StatusCode);

        var marks = await JsonBodyAsync(token, "PUT", $"/api/v1/me/artists/{Melvins}/marks", new { favourite = true, tags = ThreeTags });
        Assert.True(marks.GetProperty("favourite").GetBoolean());
        Assert.Equal(["live", "Sludge"], marks.GetProperty("tags").EnumerateArray().Select(t => t.GetString()));
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(token, "PUT", $"/api/v1/me/artists/{Melvins}/marks", new { favourite = true, tags = BadTags })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Send(token, "PUT", $"/api/v1/me/artists/{Unknown}/marks", new { favourite = true, tags = Array.Empty<string>() })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Send(token, "GET", $"/api/v1/me/artists/{Unknown}/marks")).StatusCode);
        Assert.Equal(2, (await JsonAsync(token, "GET", "/api/v1/me/tags")).GetArrayLength());

        using var map = await Send(token, "POST", "/api/v1/me/maps", new { name = "Marked", artists = new[] { Melvins, Nirvana } });
        var mapId = (await map.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        var view = await JsonAsync(token, "GET", $"/api/v1/me/maps/{mapId}");
        Assert.Equal("kin", Assert.Single(view.GetProperty("personalLinks").EnumerateArray()).GetProperty("label").GetString());
        Assert.Equal(Melvins, Assert.Single(view.GetProperty("favourites").EnumerateArray()).GetString());
        Assert.Equal(2, Assert.Single(view.GetProperty("tags").EnumerateArray()).GetProperty("names").GetArrayLength());

        var share = (await JsonAsync(token, "PUT", $"/api/v1/me/maps/{mapId}/share")).GetProperty("token").GetString();
        using (var shared = await Send(null, "GET", $"/api/v1/shared/maps/{share}"))
        {
            var body = await shared.Content.ReadFromJsonAsync<JsonElement>();
            var link = Assert.Single(body.GetProperty("personalLinks").EnumerateArray());
            Assert.Equal("kin", link.GetProperty("label").GetString());
            Assert.False(link.TryGetProperty("id", out _));
            Assert.False(body.TryGetProperty("favourites", out _));
            Assert.False(body.TryGetProperty("tags", out _));
        }

        var other = TestTokens.User("marks-other-" + Guid.NewGuid());
        Assert.Equal(0, (await JsonAsync(other, "GET", $"/api/v1/me/links?artist={Melvins}")).GetArrayLength());
        Assert.Equal(HttpStatusCode.NotFound, (await Send(other, "DELETE", $"/api/v1/me/links/{linkId}")).StatusCode);
        Assert.False((await JsonAsync(other, "GET", $"/api/v1/me/artists/{Melvins}/marks")).GetProperty("favourite").GetBoolean());
        Assert.Equal(HttpStatusCode.NoContent, (await Send(token, "DELETE", $"/api/v1/me/links/{linkId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Send(token, "DELETE", $"/api/v1/me/links/{linkId}")).StatusCode);
    }

    private async Task<JsonElement> JsonBodyAsync(string token, string method, string path, object body)
    {
        using var response = await Send(token, method, path, body);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    [Fact]
    public async Task A_map_exports_as_a_byte_identical_obsidian_vault_and_only_for_its_owner_fr096()
    {
        var owner = TestTokens.User("vault-" + Guid.NewGuid());
        using var created = await Send(owner, "POST", "/api/v1/me/maps", new { name = "Seattle roots", artists = new[] { KingsX, Melvins } });
        var mapId = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.OK, (await Send(owner, "PUT", $"/api/v1/me/notes/artist/{KingsX}", new { body = "Gretchen *goes* to Nebraska." })).StatusCode);

        using var first = await Send(owner, "POST", $"/api/v1/me/maps/{mapId}/export/obsidian?exportedAt=false&locale=nl");
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal("application/zip", first.Content.Headers.ContentType?.MediaType);
        Assert.Equal("sonstellation-seattle-roots.zip", first.Content.Headers.ContentDisposition?.FileName?.Trim('"'));
        Assert.Contains("no-store", first.Headers.CacheControl?.ToString() ?? "", StringComparison.Ordinal);
        var bytes = await first.Content.ReadAsByteArrayAsync();
        using var again = await Send(owner, "POST", $"/api/v1/me/maps/{mapId}/export/obsidian?exportedAt=false&locale=nl");
        Assert.Equal(bytes, await again.Content.ReadAsByteArrayAsync());

        using var zip = new System.IO.Compression.ZipArchive(new MemoryStream(bytes));
        Assert.Equal(3, zip.Entries.Count);
        Assert.Equal("sonstellation-seattle-roots/index.md", zip.Entries[0].FullName);
        var texts = zip.Entries.Select(e => new StreamReader(e.Open()).ReadToEnd()).ToList();
        var kingsX = texts.Single(t => t.Contains($"mbid: \"{KingsX}\"", StringComparison.Ordinal));
        Assert.Contains("Gretchen *goes* to Nebraska.", kingsX, StringComparison.Ordinal);
        Assert.Contains($"/nl/artist/{KingsX}", kingsX, StringComparison.Ordinal);
        Assert.DoesNotContain("exported_at", string.Concat(texts), StringComparison.Ordinal);

        using var stamped = await Send(owner, "POST", $"/api/v1/me/maps/{mapId}/export/obsidian");
        using var stampedZip = new System.IO.Compression.ZipArchive(new MemoryStream(await stamped.Content.ReadAsByteArrayAsync()));
        Assert.Contains("exported_at:", new StreamReader(stampedZip.Entries[0].Open()).ReadToEnd(), StringComparison.Ordinal);

        Assert.Equal(HttpStatusCode.BadRequest, (await Send(owner, "POST", $"/api/v1/me/maps/{mapId}/export/obsidian?locale=de")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await Send(TestTokens.User("thief-" + Guid.NewGuid()), "POST", $"/api/v1/me/maps/{mapId}/export/obsidian")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Send(null, "POST", $"/api/v1/me/maps/{mapId}/export/obsidian")).StatusCode);
    }

    [Theory]
    [InlineData("not-a-token")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAA")]
    public async Task An_unknown_or_malformed_share_link_is_not_found(string token) =>
        Assert.Equal(HttpStatusCode.NotFound, (await Send(null, "GET", $"/api/v1/shared/maps/{token}")).StatusCode);

    private async Task<JsonElement> JsonAsync(string token, string method, string path)
    {
        using var response = await Send(token, method, path);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private async Task<JsonElement> MeAsync(string token)
    {
        using var response = await Send(token, "GET", "/api/v1/me");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    [Fact]
    public async Task Consent_is_off_by_default_granted_and_revoked_per_scope_with_timestamps()
    {
        var token = TestTokens.User("consent-" + Guid.NewGuid());
        using var first = await Send(token, "GET", "/api/v1/me/consents");
        Assert.Equal("no-store", first.Headers.CacheControl?.ToString());
        var overview = await first.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(("anthropic", "personal-data-consent-v2"), (overview.GetProperty("provider").GetString(), overview.GetProperty("rule").GetString()));
        Assert.False(overview.GetProperty("ownKeyUsable").GetBoolean()); // D-57: no own key yet, so nothing personal is sent whatever the consent
        Assert.False(overview.TryGetProperty("providerDpaConfirmed", out _));
        Assert.Equal(["notes", "personalLinks"], overview.GetProperty("scopes").EnumerateArray().Select(c => c.GetProperty("scope").GetString()));
        Assert.All(overview.GetProperty("scopes").EnumerateArray(), c => Assert.False(c.GetProperty("active").GetBoolean()));

        var granted = await (await Send(token, "PUT", "/api/v1/me/consents/notes")).Content.ReadFromJsonAsync<JsonElement>();
        var notes = granted.GetProperty("scopes")[0];
        Assert.True(notes.GetProperty("active").GetBoolean());
        Assert.Equal(JsonValueKind.String, notes.GetProperty("grantedAt").ValueKind);
        Assert.False(granted.GetProperty("scopes")[1].GetProperty("active").GetBoolean());

        var revoked = await (await Send(token, "DELETE", "/api/v1/me/consents/notes")).Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(revoked.GetProperty("scopes")[0].GetProperty("active").GetBoolean());
        Assert.Equal(JsonValueKind.String, revoked.GetProperty("scopes")[0].GetProperty("revokedAt").ValueKind);

        Assert.Equal(HttpStatusCode.BadRequest, (await Send(token, "PUT", "/api/v1/me/consents/Notes")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Send(null, "PUT", "/api/v1/me/consents/notes")).StatusCode);
    }

    private async Task<HttpResponseMessage> Send(string? token, string method, string path, object? body = null)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), new Uri(path, UriKind.Relative));
        if (token is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body is not null) request.Content = JsonContent.Create(body);
        return await factory.CreateClient().SendAsync(request);
    }
}
