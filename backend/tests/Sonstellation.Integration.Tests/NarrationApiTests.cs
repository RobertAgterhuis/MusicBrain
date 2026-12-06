using Sonstellation.Application.Narration;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Narration;
using Sonstellation.Infrastructure.Admin;

namespace Sonstellation.Integration.Tests;

/// <summary>
/// FR-052 / AI-07 on the real pipeline: GET /api/v1/narration/path streams start, grounded segments and end as server-sent events; a second
/// request replays the stored narration; refusals and failures arrive as one error event; the ledger records who paid, never an address.
/// The language model is a fake that narrates every hop of the route it is given (no network, no key).
/// </summary>
[Trait("Category", "Docker")]
public sealed class NarrationApiTests : IClassFixture<ApiFactory>
{
    private const string KingsX = "c8f5272e-8a94-4807-9099-70181e92fc46";
    private const string Unknown = "c3b3f3b0-1d6b-4e6c-9a0a-2b1f6d7e8a9b";
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private readonly ApiFactory _factory;
    private readonly FakeModel _model = new();
    private readonly HttpClient _client;

    public NarrationApiTests(ApiFactory factory)
    {
        _factory = factory;
        _client = factory.WithWebHostBuilder(b => b.ConfigureServices(s => s.AddScoped<ILanguageModel>(_ => _model))).CreateClient();
    }

    private sealed record Sse(string Event, JsonElement Data);

    private async Task<(HttpResponseMessage Response, List<Sse> Events)> Narrate(string query, string? token = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri("/api/v1/narration/path?" + query, UriKind.Relative));
        if (token is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var response = await _client.SendAsync(request);
        var events = new List<Sse>();
        if (response.Content.Headers.ContentType?.MediaType == "text/event-stream")
        {
            var text = await response.Content.ReadAsStringAsync();
            foreach (var block in text.Replace("\r\n", "\n", StringComparison.Ordinal).Split("\n\n", StringSplitOptions.RemoveEmptyEntries))
            {
                var lines = block.Split('\n');
                var name = lines.Single(l => l.StartsWith("event: ", StringComparison.Ordinal))[7..];
                var data = string.Join("\n", lines.Where(l => l.StartsWith("data: ", StringComparison.Ordinal)).Select(l => l[6..]));
                events.Add(new Sse(name, JsonElement.Parse(data)));
            }
        }

        return (response, events);
    }

    private async Task<string> TwoHopNeighbourAsync()
    {
        var body = await _client.GetFromJsonAsync<JsonElement>(new Uri($"/api/v1/artists/{KingsX}/neighborhood?depth=2&limit=200", UriKind.Relative));
        var direct = body.GetProperty("edges").EnumerateArray()
            .Select(e => (e.GetProperty("from").GetString(), e.GetProperty("to").GetString()))
            .Where(e => e.Item1 == KingsX || e.Item2 == KingsX)
            .SelectMany(e => new[] { e.Item1, e.Item2 }).ToHashSet();
        return body.GetProperty("nodes").EnumerateArray().Select(n => n.GetProperty("mbid").GetString()!)
            .Where(m => !direct.Contains(m)).Order(StringComparer.Ordinal).ToList()[0];
    }

    [Fact]
    public async Task A_route_is_narrated_as_server_sent_events_then_replayed_from_the_cache()
    {
        var target = await TwoHopNeighbourAsync();
        var path = await _client.GetFromJsonAsync<JsonElement>(new Uri($"/api/v1/paths?from={KingsX}&to={target}&types=member_of,side_project,collaboration", UriKind.Relative));
        var hopIds = path.GetProperty("hops").EnumerateArray().Select(h => h.GetProperty("relation").GetProperty("id").GetString()).ToList();

        var (response, events) = await Narrate($"from={KingsX}&to={target}&types=member_of,side_project,collaboration");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore, response.Headers.CacheControl?.ToString());
        Assert.Equal(["start", .. hopIds.Select(_ => "segment"), "end"], events.Select(e => e.Event));
        Assert.All(events, e => Assert.Equal(e.Event, e.Data.GetProperty("type").GetString()));
        var start = events[0].Data;
        Assert.False(start.GetProperty("cached").GetBoolean());
        Assert.Equal(NarrationPrompt.PathVersion, start.GetProperty("promptVersion").GetString());
        Assert.Equal(path.GetProperty("dataVersion").GetString(), start.GetProperty("dataVersion").GetString());
        for (var i = 0; i < hopIds.Count; i++)
        {
            var segment = events[i + 1].Data.GetProperty("segment");
            Assert.Equal(i, segment.GetProperty("hopIndex").GetInt32());
            Assert.Equal([hopIds[i]], segment.GetProperty("evidenceRelationIds").EnumerateArray().Select(x => x.GetString()));
            Assert.False(segment.TryGetProperty("evidenceSnippetIds", out _));
        }

        var end = events[^1].Data;
        Assert.Equal((hopIds.Count, 1, 1.0), (end.GetProperty("segmentsEmitted").GetInt32(), end.GetProperty("segmentsDropped").GetInt32(),
            end.GetProperty("evidenceCoverage").GetDouble()));

        var calls = _model.Calls;
        var (_, replay) = await Narrate($"from={KingsX}&to={target}&types=member_of,side_project,collaboration");
        Assert.Equal(calls, _model.Calls);
        Assert.True(replay[0].Data.GetProperty("cached").GetBoolean());
        Assert.Equal(start.GetProperty("narrationId").GetString(), replay[0].Data.GetProperty("narrationId").GetString());
        Assert.Equal(events.Skip(1).Select(e => e.Data.GetRawText()), replay.Skip(1).Select(e => e.Data.GetRawText()));
    }

    [Fact]
    public async Task The_ledger_charges_users_by_subject_and_anonymous_callers_by_a_keyed_hash()
    {
        var target = await TwoHopNeighbourAsync();
        await Narrate($"from={KingsX}&to={target}&maxHops=5", TestTokens.User("ledger-user"));
        await Narrate($"from={KingsX}&to={target}&maxHops=4");

        await using var scope = _factory.Services.CreateAsyncScope();
        var rows = await scope.ServiceProvider.GetRequiredService<AdminDbContext>().AiUsage.AsNoTracking().ToListAsync();
        Assert.Contains(rows, r => r.Bucket == "user:ledger-user" && r.Status == "settled" && r.CostEur > 0 && r.InputTokens == 1000);
        var anonymous = rows.Where(r => !r.Bucket.StartsWith("user:", StringComparison.Ordinal)).ToList();
        Assert.NotEmpty(anonymous);
        Assert.All(anonymous, r => Assert.Matches("^anon:[0-9a-f]{32}$", r.Bucket));
        Assert.All(rows, r => Assert.Equal("path", r.Kind));
    }

    [Fact]
    public async Task A_used_up_quota_answers_one_error_event_and_never_calls_the_model()
    {
        var target = await TwoHopNeighbourAsync();
        var admin = TestTokens.Admin();
        var settings = await AdminGet(admin);
        await AdminPut(admin, settings, quota: 0);
        try
        {
            var calls = _model.Calls;
            var (response, events) = await Narrate($"from={KingsX}&to={target}&maxHops=3", TestTokens.User("quota-user"));
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var error = Assert.Single(events);
            Assert.Equal(("error", "quota_exceeded"), (error.Event, error.Data.GetProperty("code").GetString()));
            Assert.Equal(calls, _model.Calls);
        }
        finally
        {
            await AdminPut(admin, await AdminGet(admin), quota: 50);
        }
    }

    [Fact]
    public async Task A_failing_provider_answers_start_then_one_error_event()
    {
        var target = await TwoHopNeighbourAsync();
        _model.Fail = true;
        var (_, events) = await Narrate($"from={KingsX}&to={target}&maxHops=2");
        Assert.Equal(["start", "error"], events.Select(e => e.Event));
        Assert.Equal("provider_unavailable", events[1].Data.GetProperty("code").GetString());
    }

    [Fact]
    public async Task A_route_that_is_not_found_answers_one_path_not_found_event()
    {
        var target = await TwoHopNeighbourAsync();
        var (response, events) = await Narrate($"from={KingsX}&to={target}&maxHops=1");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var error = Assert.Single(events);
        Assert.Equal("path_not_found", error.Data.GetProperty("code").GetString());
    }

    [Theory]
    [InlineData("from=" + KingsX + "&to=" + KingsX, "to")]
    [InlineData("from=" + KingsX + "&to=" + Unknown + "&maxHops=9", "maxHops")]
    [InlineData("from=" + KingsX + "&to=" + Unknown + "&types=married_to", "types")]
    public async Task Invalid_queries_answer_400_before_any_stream(string query, string field)
    {
        var (response, _) = await Narrate(query);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(problem.GetProperty("errors").TryGetProperty(field, out _));
    }

    [Fact]
    public async Task An_unknown_artist_answers_404_before_any_stream()
    {
        var (response, _) = await Narrate($"from={KingsX}&to={Unknown}");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Admin_settings_carry_the_price_table_and_keep_it_when_an_update_leaves_it_out()
    {
        var admin = TestTokens.Admin();
        var before = await AdminGet(admin);
        Assert.Equal(["claude-haiku-5-5", "claude-sonnet-5-5"], before.GetProperty("prices").EnumerateArray().Select(p => p.GetProperty("model").GetString()));

        await AdminPut(admin, before, quota: 49);
        var kept = await AdminGet(admin);
        Assert.Equal(before.GetProperty("prices").GetRawText(), kept.GetProperty("prices").GetRawText());

        using var invalid = new HttpRequestMessage(HttpMethod.Put, new Uri("/api/v1/admin/settings", UriKind.Relative))
        {
            Content = JsonContent.Create(Body(kept, 49, new[] { new { model = "m", inputEurPerMillion = -1m, outputEurPerMillion = 1m } }), options: Web),
        };
        invalid.Headers.Authorization = new AuthenticationHeaderValue("Bearer", admin);
        var refused = await _client.SendAsync(invalid);
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.True((await refused.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errors").TryGetProperty("prices", out _));
        await AdminPut(admin, kept, quota: 50);
    }

    /// <summary>
    /// FR-111 / ADR 0011 end to end: with a confirmed agreement and the notes consent, the listener's note on an artist of the route reaches the
    /// prompt, the start event says so and the narration is stored in the owner's store only; after revoking, the next request is public again.
    /// </summary>
    [Fact]
    public async Task A_consented_note_reaches_the_prompt_stays_out_of_the_shared_cache_and_stops_after_revocation()
    {
        var admin = TestTokens.Admin();
        var settings = await AdminGet(admin);
        await AdminPut(admin, settings, quota: settings.GetProperty("narrationsPerUserPerDay").GetInt32(), dpa: true);
        try
        {
            var user = TestTokens.User("narrating-" + Guid.NewGuid());
            var target = await TwoHopNeighbourAsync();
            const string query = "types=member_of,side_project,collaboration&maxHops=5"; // its own route id: other tests narrate the default
            Assert.Equal(HttpStatusCode.OK, (await Personal(user, HttpMethod.Put, $"/api/v1/me/notes/artist/{KingsX}", new { body = "MY-PRIVATE-MARKER" })).StatusCode);

            var (_, before) = await Narrate($"from={KingsX}&to={target}&{query}", user);
            Assert.False(before[0].Data.GetProperty("personalDataIncluded").GetBoolean());
            Assert.DoesNotContain("MY-PRIVATE-MARKER", _model.LastUserPrompt, StringComparison.Ordinal);

            Assert.Equal(HttpStatusCode.OK, (await Personal(user, HttpMethod.Put, "/api/v1/me/consents/notes", null)).StatusCode);
            var (_, mine) = await Narrate($"from={KingsX}&to={target}&{query}", user);
            Assert.True(mine[0].Data.GetProperty("personalDataIncluded").GetBoolean());
            Assert.Equal(NarrationPrompt.PersonalPathVersion, mine[0].Data.GetProperty("promptVersion").GetString());
            Assert.Contains("MY-PRIVATE-MARKER", _model.LastUserPrompt, StringComparison.Ordinal);
            Assert.Equal(1L, await ScalarAsync("SELECT count(*) FROM personal.narration"));
            Assert.Equal(0L, await ScalarAsync("SELECT count(*) FROM narration.narration_record WHERE kind = 'path-personal'"));

            // Another listener on the same route gets the public narration, never this one.
            var (_, theirs) = await Narrate($"from={KingsX}&to={target}&{query}", TestTokens.User("other-" + Guid.NewGuid()));
            Assert.False(theirs[0].Data.GetProperty("personalDataIncluded").GetBoolean());

            Assert.Equal(HttpStatusCode.OK, (await Personal(user, HttpMethod.Delete, "/api/v1/me/consents/notes", null)).StatusCode);
            Assert.Equal(0L, await ScalarAsync("SELECT count(*) FROM personal.narration"));
            var (_, after) = await Narrate($"from={KingsX}&to={target}&{query}", user);
            Assert.False(after[0].Data.GetProperty("personalDataIncluded").GetBoolean());
        }
        finally
        {
            await AdminPut(admin, await AdminGet(admin), quota: settings.GetProperty("narrationsPerUserPerDay").GetInt32(), dpa: false);
        }
    }

    private async Task<HttpResponseMessage> Personal(string token, HttpMethod method, string path, object? body)
    {
        using var request = new HttpRequestMessage(method, new Uri(path, UriKind.Relative));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body is not null) request.Content = JsonContent.Create(body, options: Web);
        return await _client.SendAsync(request);
    }

    private async Task<long> ScalarAsync(string sql)
    {
        await using var connection = await _factory.Services.GetRequiredService<Npgsql.NpgsqlDataSource>().OpenConnectionAsync();
        await using var command = new Npgsql.NpgsqlCommand(sql, connection);
        return (long)(await command.ExecuteScalarAsync())!;
    }

    private async Task<JsonElement> AdminGet(string token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri("/api/v1/admin/settings", UriKind.Relative));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var response = await _client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private async Task AdminPut(string token, JsonElement current, int quota, bool dpa = false)
    {
        using var request = new HttpRequestMessage(HttpMethod.Put, new Uri("/api/v1/admin/settings", UriKind.Relative))
        {
            Content = JsonContent.Create(Body(current, quota, null, dpa), options: Web),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        (await _client.SendAsync(request)).EnsureSuccessStatusCode();
    }

    private static object Body(JsonElement s, int quota, object? prices, bool dpa = false) => new
    {
        provider = s.GetProperty("provider").GetString(),
        narrationModel = s.GetProperty("narrationModel").GetString(),
        queryModel = s.GetProperty("queryModel").GetString(),
        openAiCompatibleBaseUrl = (string?)null,
        monthlyCapEur = s.GetProperty("monthlyCapEur").GetDecimal(),
        narrationsPerUserPerDay = quota,
        queriesPerUserPerDay = s.GetProperty("queriesPerUserPerDay").GetInt32(),
        version = s.GetProperty("version").GetInt32(),
        prices,
        providerDpaConfirmed = dpa,
    };

    /// <summary>Narrates each hop of the route in the prompt, citing that hop's relation, plus one invented citation (dropped).</summary>
    private sealed class FakeModel : ILanguageModel
    {
        private int _calls;

        public int Calls => _calls;

        public bool Fail { get; set; }

        public string LastUserPrompt { get; private set; } = "";

        public async IAsyncEnumerable<ModelChunk> StreamAsync(LanguageModelRequest request, [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _calls);
            LastUserPrompt = request.UserPrompt;
            await Task.Yield();
            if (Fail) throw new LanguageModelException(LanguageModelFailure.Unavailable, "fake outage");
            var json = request.UserPrompt[(request.UserPrompt.IndexOf("<route>\n", StringComparison.Ordinal) + 8)..request.UserPrompt.IndexOf("\n</route>", StringComparison.Ordinal)];
            using var route = JsonDocument.Parse(json);
            var segments = route.RootElement.GetProperty("hops").EnumerateArray().Select(h => new
            {
                hopIndex = (int?)h.GetProperty("hopIndex").GetInt32(),
                text = $"{h.GetProperty("from").GetString()} and {h.GetProperty("to").GetString()} ({h.GetProperty("type").GetString()}).",
                evidenceRelationIds = new[] { h.GetProperty("relationId").GetString()! },
            }).Append(new { hopIndex = (int?)null, text = "Invented.", evidenceRelationIds = new[] { Guid.Empty.ToString() } });
            var answer = JsonSerializer.Serialize(new { schemaVersion = "1.0", segments });
            for (var i = 0; i < answer.Length; i += 11) yield return new ModelText(answer.Substring(i, Math.Min(11, answer.Length - i)));
            yield return new ModelUsage(1000, 200);
        }
    }
}
