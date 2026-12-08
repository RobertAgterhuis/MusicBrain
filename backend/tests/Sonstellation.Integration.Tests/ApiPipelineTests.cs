using Sonstellation.Domain.Common;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;

namespace Sonstellation.Integration.Tests;

/// <summary>The real HTTP pipeline (routing, validation, problem details, headers, health, OpenAPI, ETag) on the fixture catalog.</summary>
[Trait("Category", "Docker")]
public sealed class ApiPipelineTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string KingsX = "c8f5272e-8a94-4807-9099-70181e92fc46";
    private const string Unknown = "c3b3f3b0-1d6b-4e6c-9a0a-2b1f6d7e8a9b";
    // Slice 4.9: the catalogue is for people on the user list; AccessApiTests holds what everybody else gets.
    private readonly HttpClient _client = factory.CreateReader();

    [Fact]
    public void In_production_the_api_does_not_log_every_sql_command()
    {
        // Found by the clean-install rehearsal (slice 4.6): the API container wrote each SQL statement at Information — also for its own
        // health check every five seconds — into a container log that Docker Engine's default driver never rotates. As the worker (4.2).
        var folder = Path.GetDirectoryName(typeof(Program).Assembly.Location)!;
        var settings = Microsoft.Extensions.Configuration.JsonConfigurationExtensions.AddJsonFile(
            Microsoft.Extensions.Configuration.JsonConfigurationExtensions.AddJsonFile(
                new Microsoft.Extensions.Configuration.ConfigurationBuilder(), Path.Combine(folder, "appsettings.json"), optional: false),
            Path.Combine(folder, "appsettings.Production.json"), optional: false).Build();

        Assert.Equal("Warning", settings["Logging:LogLevel:Npgsql"]);
        Assert.Equal("Warning", settings["Logging:LogLevel:Microsoft.EntityFrameworkCore"]);
        Assert.Equal("Information", settings["Logging:LogLevel:Default"]);
    }

    [Theory]
    [InlineData("/health/live")]
    [InlineData("/health/ready")]
    [InlineData("/health/startup")]
    public async Task Health_endpoints_answer_healthy(string path)
    {
        var response = await _client.GetAsync(new Uri(path, UriKind.Relative));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Healthy", await response.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("GET", "/api/v1/me/notes", null, "FR-092")]
    public async Task Later_phases_answer_501_with_the_requirement_and_phase(string method, string path, string? json, string requirement)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), new Uri(path, UriKind.Relative));
        if (json is not null) request.Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json");
        // Personal endpoints need a signed-in user first (FR-090); behind that they still answer 501.
        if (path.StartsWith("/api/v1/me", StringComparison.Ordinal))
        {
            request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", TestTokens.User());
        }

        var response = await _client.SendAsync(request);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(HttpStatusCode.NotImplemented, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.StartsWith(requirement, problem.GetProperty("detail").GetString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("GET", "/api/v1/paths?from=" + KingsX + "&to=" + KingsX, null, "to")]
    [InlineData("GET", "/api/v1/paths?from=00000000-0000-0000-0000-000000000000&to=" + KingsX, null, "from")]
    [InlineData("POST", "/api/v1/query", """{"question":" "}""", "question")]
    [InlineData("POST", "/api/v1/query", """{"question":"QUESTION_301"}""", "question")]
    public async Task Invalid_input_to_later_phase_endpoints_is_a_validation_problem(string method, string path, string? json, string field)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), new Uri(path, UriKind.Relative));
        if (json is not null) request.Content = new StringContent(json.Replace("QUESTION_301", new string('a', 301), StringComparison.Ordinal), System.Text.Encoding.UTF8, "application/json");
        var response = await _client.SendAsync(request);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True(problem.GetProperty("errors").TryGetProperty(field, out _), $"no error for '{field}'");
    }

    [Fact]
    public async Task Search_finds_kings_x_typed_with_an_ascii_apostrophe()
    {
        var body = await _client.GetFromJsonAsync<JsonElement>(new Uri("/api/v1/search?q=King%27s%20X", UriKind.Relative));

        Assert.Equal(KingsX, body.GetProperty("hits")[0].GetProperty("mbid").GetString());
        Assert.Contains("mb-", body.GetProperty("dataVersion").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_neighbourhood_of_kings_x_shows_its_members_with_sources()
    {
        var body = await _client.GetFromJsonAsync<JsonElement>(new Uri($"/api/v1/artists/{KingsX}/neighborhood", UriKind.Relative));
        var names = body.GetProperty("nodes").EnumerateArray().Select(n => n.GetProperty("name").GetString()).ToList();
        var edges = body.GetProperty("edges").EnumerateArray().ToList();

        Assert.Equal(KingsX, body.GetProperty("center").GetString());
        Assert.Contains("Doug Pinnick", names);
        Assert.Contains("Ty Tabor", names);
        Assert.Contains("Jerry Gaskill", names);
        Assert.Contains(edges, e => e.GetProperty("type").GetString() == "member_of" && e.GetProperty("source").GetString() == "musicbrainz");
        Assert.All(edges, e => Assert.False(string.IsNullOrEmpty(e.GetProperty("license").GetString())));
    }

    [Fact]
    public async Task Above_the_node_cap_the_rest_folds_into_clusters_per_relation_type_fr_013()
    {
        var full = await _client.GetFromJsonAsync<JsonElement>(new Uri($"/api/v1/artists/{KingsX}/neighborhood", UriKind.Relative));
        var capped = await _client.GetFromJsonAsync<JsonElement>(new Uri($"/api/v1/artists/{KingsX}/neighborhood?limit=5", UriKind.Relative));
        static int Hidden(JsonElement body) => body.GetProperty("clusters").EnumerateArray().Sum(c => c.GetProperty("hiddenCount").GetInt32());
        // nodes = the centre + at most `limit` neighbours; every neighbour beyond the cap is counted in exactly one cluster.
        var neighbours = full.GetProperty("nodes").GetArrayLength() - 1 + Hidden(full);
        var clusters = capped.GetProperty("clusters").EnumerateArray().ToList();

        Assert.True(neighbours > 5, "King's X needs more than 5 neighbours for this test");
        Assert.Equal(1 + 5, capped.GetProperty("nodes").GetArrayLength());
        Assert.Equal(KingsX, capped.GetProperty("nodes")[0].GetProperty("mbid").GetString());
        Assert.NotEmpty(clusters);
        Assert.Equal(neighbours - 5, Hidden(capped));
        Assert.All(clusters, c => Assert.False(string.IsNullOrEmpty(c.GetProperty("relationType").GetString())));
        // Edges only between shown nodes and the centre (a folded artist never appears as an edge end).
        var shown = capped.GetProperty("nodes").EnumerateArray().Select(n => n.GetProperty("mbid").GetString()).Append(KingsX).ToHashSet();
        Assert.All(capped.GetProperty("edges").EnumerateArray(), e =>
        {
            Assert.Contains(e.GetProperty("from").GetString(), shown);
            Assert.Contains(e.GetProperty("to").GetString(), shown);
        });
    }

    [Fact]
    public async Task The_same_request_gives_the_same_bytes_and_a_matching_etag_answers_304()
    {
        var uri = new Uri($"/api/v1/artists/{KingsX}/neighborhood?depth=2", UriKind.Relative);
        using var first = await _client.GetAsync(uri);
        using var second = await _client.GetAsync(uri);
        Assert.Equal(await first.Content.ReadAsByteArrayAsync(), await second.Content.ReadAsByteArrayAsync());
        Assert.Equal(first.Headers.ETag, second.Headers.ETag);

        using var conditional = new HttpRequestMessage(HttpMethod.Get, uri);
        conditional.Headers.IfNoneMatch.Add(first.Headers.ETag!);
        using var notModified = await _client.SendAsync(conditional);
        Assert.Equal(HttpStatusCode.NotModified, notModified.StatusCode);
    }

    [Fact]
    public async Task Artist_detail_carries_attribution_and_only_http_links()
    {
        var body = await _client.GetFromJsonAsync<JsonElement>(new Uri($"/api/v1/artists/{KingsX}", UriKind.Relative));

        Assert.Contains(body.GetProperty("attributions").EnumerateArray(), a => a.GetProperty("license").GetString() == "CC0-1.0");
        Assert.All(body.GetProperty("links").EnumerateArray(),
            l => Assert.StartsWith("http", l.GetProperty("url").GetString(), StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_discography_lists_albums_first_in_release_order_fr_040()
    {
        var body = await _client.GetFromJsonAsync<JsonElement>(new Uri($"/api/v1/artists/{KingsX}", UriKind.Relative));
        var disco = body.GetProperty("discography");
        var items = disco.GetProperty("items").EnumerateArray().ToList();
        Assert.NotEmpty(items);
        Assert.True(disco.GetProperty("total").GetInt32() >= items.Count);
        Assert.Equal("Out of the Silent Planet", items[0].GetProperty("title").GetString());
        Assert.Equal("album", items[0].GetProperty("kind").GetString());
        Assert.StartsWith("1988", items[0].GetProperty("firstReleased").GetString(), StringComparison.Ordinal);
        // Order: kind rank, then first release year (unknown last); never an album after a single.
        var kinds = items.Select(i => i.GetProperty("kind").GetString()).ToList();
        var rank = new[] { "album", "ep", "single", "broadcast", "other" };
        Assert.Equal(kinds.OrderBy(k => Array.IndexOf(rank, k)).ToList(), kinds);
        var albumYears = items.Where(i => i.GetProperty("kind").GetString() == "album" && i.GetProperty("firstReleased").ValueKind == JsonValueKind.String)
            .Select(i => int.Parse(i.GetProperty("firstReleased").GetString()![..4], System.Globalization.CultureInfo.InvariantCulture)).ToList();
        Assert.Equal(albumYears.Order().ToList(), albumYears);
    }

    [Fact]
    public async Task Non_commercial_genres_come_with_their_licence_and_disappear_in_commercial_mode()
    {
        var uri = new Uri($"/api/v1/artists/{KingsX}", UriKind.Relative);
        var normal = await _client.GetFromJsonAsync<JsonElement>(uri);
        Assert.NotEmpty(normal.GetProperty("genres").EnumerateArray());
        Assert.Contains(normal.GetProperty("attributions").EnumerateArray(), a => a.GetProperty("license").GetString() == "CC-BY-NC-SA-3.0");

        using var commercial = factory.WithWebHostBuilder(b => b.UseSetting("Licensing:CommercialMode", "true")).CreateReader();
        var body = await commercial.GetFromJsonAsync<JsonElement>(uri);
        Assert.Empty(body.GetProperty("genres").EnumerateArray());
        Assert.DoesNotContain(body.GetProperty("attributions").EnumerateArray(), a => a.GetProperty("license").GetString() == "CC-BY-NC-SA-3.0");
    }

    [Theory]
    [InlineData("", "en", "SYNTHETIC TEST TEXT")]
    [InlineData("?lang=nl", "nl", "SYNTHETISCHE TESTTEKST")]
    public async Task The_bio_comes_in_the_asked_language_with_a_revision_link_and_cc_by_sa(string query, string language, string textStart)
    {
        var body = await _client.GetFromJsonAsync<JsonElement>(new Uri($"/api/v1/artists/{KingsX}{query}", UriKind.Relative));
        var bio = body.GetProperty("bio");

        Assert.Equal(language, bio.GetProperty("language").GetString());
        Assert.StartsWith(textStart, bio.GetProperty("text").GetString(), StringComparison.Ordinal);
        Assert.Equal("CC-BY-SA-4.0", bio.GetProperty("attribution").GetProperty("license").GetString());
        Assert.Contains("oldid=", bio.GetProperty("attribution").GetProperty("url").GetString(), StringComparison.Ordinal);
    }

    private const string DreamTheater = "28503ab7-8bf2-4666-a7bd-2644bfc7cb1d";

    [Fact]
    public async Task The_lineup_lists_every_membership_in_order_fr_031()
    {
        var body = await _client.GetFromJsonAsync<JsonElement>(new Uri($"/api/v1/groups/{DreamTheater}/lineup", UriKind.Relative));

        Assert.Equal("lineup-order-v1", body.GetProperty("orderRule").GetString());
        var members = body.GetProperty("members").EnumerateArray().ToList();
        Assert.True(members.Count >= 10);
        var starts = members.Select(m => m.GetProperty("memberships").EnumerateArray()
            .Select(r => r.GetProperty("period").GetProperty("begin").GetString()).Where(b => b is not null).Select(b => int.Parse(b![..4], CultureInfo.InvariantCulture))
            .DefaultIfEmpty(int.MaxValue).Min()).ToList();
        Assert.Equal(starts.Order(), starts);
        Assert.All(members, m => Assert.All(m.GetProperty("memberships").EnumerateArray(), r =>
        {
            Assert.Equal("member_of", r.GetProperty("type").GetString());
            Assert.Equal(DreamTheater, r.GetProperty("to").GetString());
            Assert.Equal(m.GetProperty("member").GetProperty("mbid").GetString(), r.GetProperty("from").GetString());
        }));
    }

    [Fact]
    public async Task Surprise_lands_at_distance_two_to_four_and_the_same_seed_lands_on_the_same_artist_fr_060()
    {
        var uri = new Uri($"/api/v1/surprise?from={DreamTheater}&seed=1979", UriKind.Relative);
        var first = await _client.GetFromJsonAsync<JsonElement>(uri);
        var again = await _client.GetFromJsonAsync<JsonElement>(uri);

        Assert.Equal("found", first.GetProperty("outcome").GetString());
        Assert.Equal("surprise-v1", first.GetProperty("ruleVersion").GetString());
        Assert.Equal(1979, first.GetProperty("seed").GetInt64());
        Assert.InRange(first.GetProperty("distance").GetInt32(), 2, 4);
        Assert.True(first.GetProperty("candidates").GetInt32() > 0);
        Assert.NotEqual(DreamTheater, first.GetProperty("target").GetProperty("mbid").GetString());
        Assert.Equal(first.GetProperty("target").GetProperty("mbid").GetString(), again.GetProperty("target").GetProperty("mbid").GetString());
    }

    [Fact]
    public async Task Different_seeds_reach_different_artists_fr_060()
    {
        var targets = new HashSet<string?>();
        for (var seed = 0; seed < 12; seed++)
        {
            var body = await _client.GetFromJsonAsync<JsonElement>(new Uri($"/api/v1/surprise?from={DreamTheater}&seed={seed}", UriKind.Relative));
            targets.Add(body.GetProperty("target").GetProperty("mbid").GetString());
        }

        Assert.True(targets.Count > 1);
    }

    [Theory]
    [InlineData("seed=-1")]
    [InlineData("seed=9007199254740992")]
    [InlineData("seed=1&lens=moods")]
    [InlineData("seed=1&types=friends")]
    public async Task A_bad_surprise_request_is_refused(string query) =>
        Assert.Equal(HttpStatusCode.BadRequest, (await _client.GetAsync(new Uri($"/api/v1/surprise?from={DreamTheater}&{query}", UriKind.Relative))).StatusCode);

    [Fact]
    public async Task A_surprise_from_an_unknown_artist_is_not_found() =>
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync(new Uri($"/api/v1/surprise?from={Unknown}&seed=1", UriKind.Relative))).StatusCode);

    [Fact]
    public async Task Discogs_credits_appear_in_the_credits_lens_with_source_and_licence_d27()
    {
        const string nirvana = "5b11f4ce-a62d-471e-81fc-a69a8278c7da";
        const string melvins = "9ccfbc94-a4f4-42f7-b6f5-d903ab77cccb";
        var body = await _client.GetFromJsonAsync<JsonElement>(new Uri($"/api/v1/artists/{nirvana}/neighborhood?lens=credits", UriKind.Relative));
        var discogs = body.GetProperty("edges").EnumerateArray().Where(e => e.GetProperty("source").GetString() == "discogs").ToList();

        Assert.Contains(discogs, e => e.GetProperty("from").GetString() == melvins && e.GetProperty("role").GetString() == "performer");
        // Attribution per fact (FR-042): every Discogs edge names its source and licence; the web tier renders both on the row.
        Assert.All(discogs, e =>
        {
            Assert.Equal("credit", e.GetProperty("type").GetString());
            Assert.Equal("CC0-1.0", e.GetProperty("license").GetString());
            Assert.Equal(0.8, e.GetProperty("confidence").GetDouble());
            Assert.False(e.GetProperty("derived").GetBoolean());
        });
    }

    [Fact]
    public async Task An_unknown_group_has_no_lineup() =>
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync(new Uri($"/api/v1/groups/{Unknown}/lineup", UriKind.Relative))).StatusCode);

    [Fact]
    public async Task The_time_slider_hides_only_relations_whose_dates_exclude_the_year_fr_030()
    {
        var all = await _client.GetFromJsonAsync<JsonElement>(new Uri($"/api/v1/artists/{DreamTheater}/neighborhood?types=member_of", UriKind.Relative));
        var at = await _client.GetFromJsonAsync<JsonElement>(new Uri($"/api/v1/artists/{DreamTheater}/neighborhood?types=member_of&at=1999", UriKind.Relative));

        Assert.Equal("time-filter-v1", at.GetProperty("timeRule").GetString());
        Assert.Equal(1999, at.GetProperty("at").GetInt32());
        // The range is the same for every year: it is the slider's scale.
        Assert.Equal(all.GetProperty("years").GetRawText(), at.GetProperty("years").GetRawText());
        Assert.True(all.GetProperty("years").GetProperty("first").GetInt32() <= 1986);
        Assert.Empty(all.GetProperty("dateUnknownEdges").EnumerateArray());

        var kept = at.GetProperty("edges").EnumerateArray().ToList();
        Assert.True(kept.Count < all.GetProperty("edges").GetArrayLength());
        Assert.All(kept, e => Assert.NotEqual(TimeStatus.Inactive, StatusOf(e, 1999)));
        var unknown = at.GetProperty("dateUnknownEdges").EnumerateArray().Select(e => e.GetString()).ToHashSet();
        Assert.All(kept, e => Assert.Equal(StatusOf(e, 1999) == TimeStatus.DateUnknown, unknown.Contains(e.GetProperty("id").GetString())));
    }

    [Fact]
    public async Task Neighbour_filters_narrow_the_neighbourhood_and_facets_stay_fr_021()
    {
        var all = await _client.GetFromJsonAsync<JsonElement>(new Uri($"/api/v1/artists/{DreamTheater}/neighborhood", UriKind.Relative));
        Assert.Equal("neighbour-filter-v1", all.GetProperty("filterRule").GetString());
        Assert.Equal(["member_of", "side_project", "solo_project", "collaboration"], all.GetProperty("types").EnumerateArray().Select(t => t.GetString()));
        var facets = all.GetProperty("facets").EnumerateArray().ToList();
        var genre = facets.First(f => f.GetProperty("dimension").GetString() == "genre");
        var country = facets.First(f => f.GetProperty("dimension").GetString() == "country");
        var genreValue = genre.GetProperty("code").GetString()!;
        var countryValue = country.GetProperty("code").GetString()!;
        Assert.Equal(genreValue.ToLowerInvariant(), genreValue);

        var byGenre = await _client.GetFromJsonAsync<JsonElement>(new Uri($"/api/v1/artists/{DreamTheater}/neighborhood?genre={genreValue}", UriKind.Relative));
        var neighbours = byGenre.GetProperty("nodes").EnumerateArray().Where(n => n.GetProperty("mbid").GetString() != DreamTheater).ToList();
        Assert.Equal(Math.Min(genre.GetProperty("count").GetInt32(), 40), neighbours.Count);
        Assert.All(neighbours, n => Assert.Equal(genreValue, n.GetProperty("genreFamily").GetString()));
        Assert.Equal(all.GetProperty("facets").GetRawText(), byGenre.GetProperty("facets").GetRawText());

        var byCountry = await _client.GetFromJsonAsync<JsonElement>(new Uri($"/api/v1/artists/{DreamTheater}/neighborhood?country={countryValue}", UriKind.Relative));
        Assert.All(byCountry.GetProperty("nodes").EnumerateArray().Where(n => n.GetProperty("mbid").GetString() != DreamTheater),
            n => Assert.Equal(countryValue, n.GetProperty("country").GetString()));

        // Every edge connects kept nodes only: a filtered neighbour takes its relations with it.
        var ids = byCountry.GetProperty("nodes").EnumerateArray().Select(n => n.GetProperty("mbid").GetString()).ToHashSet();
        Assert.All(byCountry.GetProperty("edges").EnumerateArray(), e =>
        {
            Assert.Contains(e.GetProperty("from").GetString(), ids);
            Assert.Contains(e.GetProperty("to").GetString(), ids);
        });
    }

    [Fact]
    public async Task The_same_filtered_url_gives_the_same_response()
    {
        var uri = new Uri($"/api/v1/artists/{DreamTheater}/neighborhood?genre=metal,rock&era=1980-1999&depth=2", UriKind.Relative);
        Assert.Equal(await _client.GetStringAsync(uri), await _client.GetStringAsync(uri));
    }

    [Fact]
    public async Task A_filter_that_matches_nobody_leaves_only_the_centre()
    {
        var body = await _client.GetFromJsonAsync<JsonElement>(new Uri($"/api/v1/artists/{DreamTheater}/neighborhood?country=AQ", UriKind.Relative));

        Assert.Equal(DreamTheater, Assert.Single(body.GetProperty("nodes").EnumerateArray()).GetProperty("mbid").GetString());
        Assert.Empty(body.GetProperty("edges").EnumerateArray());
        Assert.Empty(body.GetProperty("clusters").EnumerateArray());
        Assert.NotEmpty(body.GetProperty("facets").EnumerateArray());
    }

    [Theory]
    [InlineData("genre=vaporwave", "genre")]
    [InlineData("genre=Rock", "genre")]
    [InlineData("country=us", "country")]
    [InlineData("country=AA,BB,CC,DD,EE,FF,GG,HH,II,JJ,KK", "country")]
    [InlineData("era=1980", "era")]
    [InlineData("era=1990-1980", "era")]
    [InlineData("era=0999-1980", "era")]
    public async Task Malformed_filters_are_refused(string query, string field)
    {
        var response = await _client.GetAsync(new Uri($"/api/v1/artists/{DreamTheater}/neighborhood?{query}", UriKind.Relative));
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True(problem.GetProperty("errors").TryGetProperty(field, out _));
    }

    private static TimeStatus StatusOf(JsonElement relation, int year)
    {
        var period = relation.GetProperty("period");
        static PartialDate? Year(JsonElement v) => v.ValueKind == JsonValueKind.String ? new PartialDate(int.Parse(v.GetString()![..4], CultureInfo.InvariantCulture)) : null;
        return new Period(Year(period.GetProperty("begin")), Year(period.GetProperty("end")), period.GetProperty("ended").GetBoolean()).StatusIn(year);
    }

    [Fact]
    public async Task Influences_from_wikidata_appear_in_the_sound_lens()
    {
        var body = await _client.GetFromJsonAsync<JsonElement>(new Uri($"/api/v1/artists/{DreamTheater}/neighborhood?lens=sound", UriKind.Relative));

        var edge = Assert.Single(body.GetProperty("edges").EnumerateArray());
        Assert.Equal("influenced_by", edge.GetProperty("type").GetString());
        Assert.Equal("wikidata", edge.GetProperty("source").GetString());
        Assert.Equal(KingsX, edge.GetProperty("to").GetString());
    }

    [Theory]
    [InlineData("/api/v1/artists/" + Unknown)]
    [InlineData("/api/v1/artists/" + Unknown + "/neighborhood")]
    public async Task Unknown_artists_answer_404_problem_details(string path)
    {
        var response = await _client.GetAsync(new Uri(path, UriKind.Relative));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Theory]
    [InlineData("/api/v1/search?q=", "q")]
    [InlineData("/api/v1/search?q=a&limit=21", "limit")]
    [InlineData("/api/v1/artists/" + KingsX + "/neighborhood?depth=3", "depth")]
    [InlineData("/api/v1/artists/" + KingsX + "/neighborhood?at=999", "at")]
    [InlineData("/api/v1/artists/" + KingsX + "/neighborhood?types=member_of,best_friends", "types")]
    [InlineData("/api/v1/artists/" + KingsX + "/neighborhood?lens=vibes", "lens")]
    [InlineData("/api/v1/artists/" + KingsX + "?lang=de", "lang")]
    [InlineData("/api/v1/paths?from=" + KingsX + "&to=" + KingsX, "to")]
    public async Task Invalid_input_is_rejected_at_the_boundary(string path, string field)
    {
        var response = await _client.GetAsync(new Uri(path, UriKind.Relative));
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True(problem.GetProperty("errors").TryGetProperty(field, out _), $"Expected a validation error on '{field}'.");
    }

    [Fact]
    public async Task Responses_carry_the_baseline_security_headers()
    {
        var response = await _client.GetAsync(new Uri("/health/live", UriKind.Relative));

        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("no-referrer", response.Headers.GetValues("Referrer-Policy").Single());
        Assert.Contains("frame-ancestors 'none'", response.Headers.GetValues("Content-Security-Policy").Single(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task OpenApi_document_is_served_as_version_3_1()
    {
        var doc = await _client.GetFromJsonAsync<JsonElement>(new Uri("/openapi/v1.json", UriKind.Relative));

        Assert.StartsWith("3.1", doc.GetProperty("openapi").GetString(), StringComparison.Ordinal);
        Assert.True(doc.GetProperty("paths").TryGetProperty("/api/v1/artists/{mbid}/neighborhood", out _));
    }

    [Fact]
    public async Task A_route_leaves_out_discogs_writer_credits_unless_asked_d33()
    {
        // Melvins → Nirvana: one Discogs performer credit and one writer credit (fixture), both one hop.
        const string melvins = "9ccfbc94-a4f4-42f7-b6f5-d903ab77cccb";
        const string nirvana = "5b11f4ce-a62d-471e-81fc-a69a8278c7da";
        var query = $"/api/v1/paths?from={melvins}&to={nirvana}&types=credit&maxHops=1";

        var without = await _client.GetFromJsonAsync<JsonElement>(new Uri(query, UriKind.Relative));
        var with = await _client.GetFromJsonAsync<JsonElement>(new Uri(query + "&writerCredits=true", UriKind.Relative));

        Assert.Equal("found", without.GetProperty("outcome").GetString());
        Assert.Equal(0, without.GetProperty("alternativeCount").GetInt32());
        Assert.NotEqual("writer", without.GetProperty("hops")[0].GetProperty("relation").GetProperty("role").GetString());
        Assert.Equal(1, with.GetProperty("alternativeCount").GetInt32());
        Assert.NotEqual(without.GetProperty("pathId").GetString(), with.GetProperty("pathId").GetString());
    }

    [Fact]
    public async Task Other_routes_of_equal_length_come_after_the_chosen_one_path_alternatives_v1()
    {
        // Melvins → Nirvana with writer credits: two one-hop credits, so one alternative in the shape of the chosen route.
        const string melvins = "9ccfbc94-a4f4-42f7-b6f5-d903ab77cccb";
        const string nirvana = "5b11f4ce-a62d-471e-81fc-a69a8278c7da";
        var query = $"/api/v1/paths?from={melvins}&to={nirvana}&types=credit&maxHops=1";

        var without = await _client.GetFromJsonAsync<JsonElement>(new Uri(query, UriKind.Relative));
        var with = await _client.GetFromJsonAsync<JsonElement>(new Uri(query + "&writerCredits=true", UriKind.Relative));
        var again = await _client.GetFromJsonAsync<JsonElement>(new Uri(query + "&writerCredits=true", UriKind.Relative));

        Assert.Equal("path-alternatives-v1", with.GetProperty("alternativesRule").GetString());
        Assert.Empty(without.GetProperty("alternatives").EnumerateArray());
        var alternative = Assert.Single(with.GetProperty("alternatives").EnumerateArray());
        Assert.Equal([melvins, nirvana], alternative.GetProperty("nodes").EnumerateArray().Select(n => n.GetProperty("mbid").GetString()));
        var hop = Assert.Single(alternative.GetProperty("hops").EnumerateArray());
        Assert.Equal(0, hop.GetProperty("index").GetInt32());
        Assert.NotEqual(
            with.GetProperty("hops")[0].GetProperty("relation").GetProperty("id").GetString(),
            hop.GetProperty("relation").GetProperty("id").GetString());
        Assert.Equal(with.GetProperty("alternatives").GetRawText(), again.GetProperty("alternatives").GetRawText());
    }

    [Fact]
    public async Task A_path_to_a_two_hop_neighbour_walks_from_start_to_target_fr_050()
    {
        var target = await TwoHopNeighbourAsync();
        var body = await _client.GetFromJsonAsync<JsonElement>(new Uri($"/api/v1/paths?from={KingsX}&to={target}", UriKind.Relative));

        Assert.Equal("found", body.GetProperty("outcome").GetString());
        Assert.Equal("path-rule-v2", body.GetProperty("ruleVersion").GetString());
        Assert.Matches("^[0-9a-f]{32}$", body.GetProperty("pathId").GetString());
        var nodes = body.GetProperty("nodes").EnumerateArray().Select(n => n.GetProperty("mbid").GetString()).ToList();
        var hops = body.GetProperty("hops").EnumerateArray().ToList();
        Assert.Equal(2, hops.Count);
        Assert.Equal(3, nodes.Count);
        Assert.Equal(KingsX, nodes[0]);
        Assert.Equal(target, nodes[^1]);
        for (var i = 0; i < hops.Count; i++)
        {
            Assert.Equal(i, hops[i].GetProperty("index").GetInt32());
            var relation = hops[i].GetProperty("relation");
            var ends = new[] { relation.GetProperty("from").GetString(), relation.GetProperty("to").GetString() };
            Assert.Contains(nodes[i], ends);
            Assert.Contains(nodes[i + 1], ends);
        }
    }

    [Fact]
    public async Task The_same_path_request_gives_the_same_body_twice_nfr_02()
    {
        var target = await TwoHopNeighbourAsync();
        var uri = new Uri($"/api/v1/paths?from={KingsX}&to={target}", UriKind.Relative);

        Assert.Equal(await _client.GetStringAsync(uri), await _client.GetStringAsync(uri));
    }

    [Fact]
    public async Task A_path_uses_only_the_requested_relation_types()
    {
        var target = await TwoHopNeighbourAsync();
        var body = await _client.GetFromJsonAsync<JsonElement>(
            new Uri($"/api/v1/paths?from={KingsX}&to={target}&types=member_of", UriKind.Relative));

        var outcome = body.GetProperty("outcome").GetString();
        Assert.True(outcome is "found" or "no_path", outcome);
        Assert.All(body.GetProperty("hops").EnumerateArray(), h => Assert.Equal("member_of", h.GetProperty("relation").GetProperty("type").GetString()));
    }

    [Fact]
    public async Task One_hop_limit_reports_no_path_for_a_two_hop_neighbour()
    {
        var target = await TwoHopNeighbourAsync();
        var body = await _client.GetFromJsonAsync<JsonElement>(new Uri($"/api/v1/paths?from={KingsX}&to={target}&maxHops=1", UriKind.Relative));

        Assert.Equal("no_path", body.GetProperty("outcome").GetString());
        Assert.Empty(body.GetProperty("hops").EnumerateArray());
        Assert.Empty(body.GetProperty("nodes").EnumerateArray());
    }

    [Theory]
    [InlineData("from")]
    [InlineData("to")]
    public async Task A_path_to_or_from_an_unknown_artist_is_a_404_problem(string unknownSide)
    {
        var (from, to) = unknownSide == "from" ? (Unknown, KingsX) : (KingsX, Unknown);
        var response = await _client.GetAsync(new Uri($"/api/v1/paths?from={from}&to={to}", UriKind.Relative));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Theory]
    [InlineData("maxHops=7", "maxHops")]
    [InlineData("maxHops=0", "maxHops")]
    [InlineData("types=member_of,best_friends", "types")]
    public async Task Invalid_path_parameters_are_validation_problems(string query, string field)
    {
        var response = await _client.GetAsync(new Uri($"/api/v1/paths?from={KingsX}&to={Unknown}&{query}", UriKind.Relative));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(body.GetProperty("errors").TryGetProperty(field, out _));
    }

    [Fact]
    public async Task A_path_answers_304_for_the_etag_of_the_current_data_version()
    {
        var target = await TwoHopNeighbourAsync();
        var uri = new Uri($"/api/v1/paths?from={KingsX}&to={target}", UriKind.Relative);
        var first = await _client.GetAsync(uri);
        using var again = new HttpRequestMessage(HttpMethod.Get, uri);
        again.Headers.IfNoneMatch.Add(first.Headers.ETag!);

        Assert.Equal(HttpStatusCode.NotModified, (await _client.SendAsync(again)).StatusCode);
    }

    [Fact]
    public async Task Catalog_stats_count_every_artist_and_relation_of_the_data_version_d48()
    {
        using var response = await _client.GetAsync(new Uri("/api/v1/catalog/stats", UriKind.Relative));
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();

        await using var connection = new Npgsql.NpgsqlConnection(factory.Database.ConnectionString);
        await connection.OpenAsync();
        await using var command = new Npgsql.NpgsqlCommand(
            "SELECT (SELECT count(*) FROM catalog.artist), (SELECT count(*) FROM catalog.relation), (SELECT value FROM catalog.data_version WHERE id = 1)",
            connection);
        await using var reader = await command.ExecuteReaderAsync();
        await reader.ReadAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(reader.GetInt64(0) > 0 && reader.GetInt64(1) > 0);
        Assert.Equal(reader.GetInt64(0), body.GetProperty("artists").GetInt64());
        Assert.Equal(reader.GetInt64(1), body.GetProperty("connections").GetInt64());
        Assert.Equal(reader.GetString(2), body.GetProperty("dataVersion").GetString());
        Assert.Equal(["artists", "connections", "dataVersion"], body.EnumerateObject().Select(p => p.Name));
        Assert.Equal("public, max-age=3600", response.Headers.CacheControl?.ToString());
    }

    [Fact]
    public async Task Catalog_stats_answer_304_for_the_etag_of_the_current_data_version()
    {
        var uri = new Uri("/api/v1/catalog/stats", UriKind.Relative);
        using var first = await _client.GetAsync(uri);
        using var second = await _client.GetAsync(uri);
        Assert.NotNull(first.Headers.ETag);
        Assert.Equal(first.Headers.ETag, second.Headers.ETag);

        using var again = new HttpRequestMessage(HttpMethod.Get, uri);
        again.Headers.IfNoneMatch.Add(first.Headers.ETag!);
        using var notModified = await _client.SendAsync(again);

        Assert.Equal(HttpStatusCode.NotModified, notModified.StatusCode);
        Assert.Equal("public, max-age=3600", notModified.Headers.CacheControl?.ToString());
    }

    /// <summary>The smallest MBID in King's X's depth-2 neighbourhood that is not directly related to King's X.</summary>
    private async Task<string> TwoHopNeighbourAsync()
    {
        var body = await _client.GetFromJsonAsync<JsonElement>(new Uri($"/api/v1/artists/{KingsX}/neighborhood?depth=2&limit=200", UriKind.Relative));
        var direct = body.GetProperty("edges").EnumerateArray()
            .Select(e => (e.GetProperty("from").GetString(), e.GetProperty("to").GetString()))
            .Where(e => e.Item1 == KingsX || e.Item2 == KingsX)
            .SelectMany(e => new[] { e.Item1, e.Item2 }).ToHashSet();
        return body.GetProperty("nodes").EnumerateArray().Select(n => n.GetProperty("mbid").GetString()!)
            .Where(m => !direct.Contains(m)).Order(StringComparer.Ordinal).First();
    }
}
