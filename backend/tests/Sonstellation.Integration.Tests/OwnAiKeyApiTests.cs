using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Sonstellation.Infrastructure.Admin;
using Sonstellation.Infrastructure.Narration;

namespace Sonstellation.Integration.Tests;

/// <summary>
/// D-57, the core rule end to end (Critical): <b>the solution never uses another user's key.</b> The real API, the real adapters and the
/// real stores on PostgreSQL; only the provider is an HTTP stub that records every outgoing request. A call goes out with the asker's own
/// key or not at all — there is no installation key and no fallback — and a key never shows up in a response, a log line, a span or the
/// database as text.
/// </summary>
[Trait("Category", "Docker")]
public sealed class OwnAiKeyApiTests : IClassFixture<ApiFactory>, IDisposable
{
    public void Dispose()
    {
        _client.Dispose();
        _provider.Dispose();
    }

    private const string KingsX = "c8f5272e-8a94-4807-9099-70181e92fc46";
    private const string KeyA = "sk-ant-api03-USER-A-ONLY-0123456789-AAAA";
    private const string KeyB = "sk-ant-api03-USER-B-ONLY-9876543210-BBBB";
    private const string RefusedKey = "sk-ant-api03-REVOKED-AT-PROVIDER-0000-RRRR";
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private readonly ApiFactory _factory;
    private readonly LanguageModelAdapterTests.Stub _provider;
    private readonly HttpClient _client;
    private readonly ConcurrentQueue<string> _answers = new();

    public OwnAiKeyApiTests(ApiFactory factory)
    {
        _factory = factory;
        _provider = new LanguageModelAdapterTests.Stub(Answer);
        // Every request here names its caller, or is nobody's (Send with a null token): no default token.
        _client = factory.WithWebHostBuilder(b => b.ConfigureServices(s =>
        {
            // Both adapters talk to the stub and to nothing else: no test here can reach a real provider.
            s.AddSingleton(new AnthropicClients(new HttpClient(_provider), "http://anthropic.stub"));
            s.AddHttpClient(OpenAiCompatibleLanguageModel.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => _provider);
        })).CreateClient();
    }

    [Fact]
    public async Task Only_the_askers_own_key_ever_leaves_and_without_one_nothing_leaves()
    {
        var spans = new ConcurrentBag<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = _ => true,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = spans.Add,
        };
        ActivitySource.AddActivityListener(listener);

        var target = await TwoHopNeighbourAsync();
        var a = TestTokens.User("core-a-" + Guid.NewGuid());
        var b = TestTokens.User("core-b-" + Guid.NewGuid());
        Assert.Equal(HttpStatusCode.OK, (await Send(a, HttpMethod.Put, "/api/v1/me/ai/key", new { key = KeyA })).StatusCode);
        var route1 = $"from={KingsX}&to={target}&maxHops=6&types=member_of,side_project,collaboration";
        var route2 = $"from={KingsX}&to={target}&maxHops=5&types=member_of,side_project,collaboration";
        var sentBefore = Sent().Count;

        // B asks, only A has a key: refused, and nothing at all goes to the provider — A's key least of all.
        var refused = await Narrate(route1, b);
        Assert.Equal(("error", "no_key"), (Assert.Single(refused).Event, refused[0].Data.GetProperty("code").GetString()));
        using (var question = await Send(b, HttpMethod.Post, "/api/v1/query", new { question = "bands from Texas" }))
        {
            Assert.Equal(HttpStatusCode.Conflict, question.StatusCode);
            Assert.Equal("no_key", (await Read(question)).GetProperty("code").GetString());
        }

        // Nobody signed in: refused by the API itself, before any stream (slice 4.9: as every catalogue read).
        using (var story = await Send(null, HttpMethod.Get, "/api/v1/narration/path?" + route1, null))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, story.StatusCode);
            Assert.Equal("sign_in_required", (await Read(story)).GetProperty("code").GetString());
        }

        using (var question = await Send(null, HttpMethod.Post, "/api/v1/query", new { question = "bands from Texas" }))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, question.StatusCode);
        }

        Assert.Equal(sentBefore, Sent().Count);

        // A asks: one call, with A's key.
        var told = await Narrate(route1, a);
        Assert.Equal("start", told[0].Event);
        Assert.Equal("end", told[^1].Event);
        var first = Assert.Single(Sent().Skip(sentBefore));
        Assert.Equal("Bearer " + KeyA, first.Headers["Authorization"]);
        Assert.StartsWith("http://anthropic.stub/", first.Uri, StringComparison.Ordinal);

        // B, still without a key, and another user who never entered one now get the stored story — no call.
        foreach (var listenerToken in new[] { b, TestTokens.User("own-key-listener-" + Guid.NewGuid()) })
        {
            var replay = await Narrate(route1, listenerToken);
            Assert.True(replay[0].Data.GetProperty("cached").GetBoolean());
            Assert.Equal(told.Skip(1).Select(e => e.Data.GetRawText()), replay.Skip(1).Select(e => e.Data.GetRawText()));
        }

        Assert.Equal(sentBefore + 1, Sent().Count);

        // B enters their own key: B's calls carry B's key, A's carry A's — also at the same moment.
        Assert.Equal(HttpStatusCode.OK, (await Send(b, HttpMethod.Put, "/api/v1/me/ai/key", new { key = KeyB })).StatusCode);
        Assert.Equal("start", (await Narrate(route2, b))[0].Event);
        Assert.Equal("Bearer " + KeyB, Sent()[^1].Headers["Authorization"]);
        var question1 = Send(a, HttpMethod.Post, "/api/v1/query", new { question = "asked-by-user-a" });
        var question2 = Send(b, HttpMethod.Post, "/api/v1/query", new { question = "asked-by-user-b" });
        Assert.All(await Task.WhenAll(question1, question2), r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        var mine = Sent().Skip(sentBefore).ToList();
        Assert.Equal(4, mine.Count);
        Assert.Equal("Bearer " + KeyA, mine.Single(r => r.Body.Contains("asked-by-user-a", StringComparison.Ordinal)).Headers["Authorization"]);
        Assert.Equal("Bearer " + KeyB, mine.Single(r => r.Body.Contains("asked-by-user-b", StringComparison.Ordinal)).Headers["Authorization"]);

        // A key travels in the Authorization header of its owner's call and nowhere else.
        Assert.All(mine, r =>
        {
            Assert.DoesNotContain(KeyA, r.Body, StringComparison.Ordinal);
            Assert.DoesNotContain(KeyB, r.Body, StringComparison.Ordinal);
            Assert.DoesNotContain(KeyA, r.Uri, StringComparison.Ordinal);
            Assert.Single(r.Headers, h => h.Value.Contains("USER-", StringComparison.Ordinal));
        });
        foreach (var token in new[] { a, b })
        {
            using var export = await Send(token, HttpMethod.Post, "/api/v1/me/export", null);
            Assert.Equal(HttpStatusCode.OK, export.StatusCode);
            using var zip = new System.IO.Compression.ZipArchive(new MemoryStream(await export.Content.ReadAsByteArrayAsync()));
            foreach (var entry in zip.Entries)
            {
                using var reader = new StreamReader(entry.Open());
                _answers.Enqueue(reader.ReadToEnd());
            }

            _answers.Enqueue(await (await Send(token, HttpMethod.Get, "/api/v1/me/ai", null)).Content.ReadAsStringAsync());
            _answers.Enqueue(await (await Send(token, HttpMethod.Get, "/api/v1/me/consents", null)).Content.ReadAsStringAsync());
        }

        _answers.Enqueue(await (await Send(TestTokens.Admin(), HttpMethod.Get, "/api/v1/admin/audit?limit=200", null)).Content.ReadAsStringAsync());
        _answers.Enqueue(await (await Send(TestTokens.Admin(), HttpMethod.Get, "/api/v1/admin/credentials", null)).Content.ReadAsStringAsync());
        Assert.Contains(_answers, t => t.Contains("\"ai_key\"", StringComparison.Ordinal) || t.Contains("\"provider\"", StringComparison.Ordinal));
        foreach (var secret in new[] { "USER-A-ONLY", "USER-B-ONLY" })
        {
            Assert.DoesNotContain(_answers, t => t.Contains(secret, StringComparison.Ordinal));
            Assert.DoesNotContain(_factory.Logs, line => line.Contains(secret, StringComparison.Ordinal));
            Assert.DoesNotContain(spans, s => s.DisplayName.Contains(secret, StringComparison.Ordinal)
                || s.TagObjects.Any(t => t.Value?.ToString()?.Contains(secret, StringComparison.Ordinal) == true)
                || s.Events.Any(e => e.Tags.Any(t => t.Value?.ToString()?.Contains(secret, StringComparison.Ordinal) == true)));
            // As a parameter, so this test's own SQL does not put the marker in the captured log.
            Assert.Equal(0L, await ScalarAsync("""
                SELECT (SELECT count(*) FROM personal.ai_key k WHERE strpos(to_jsonb(k)::text, @marker) > 0)
                     + (SELECT count(*) FROM admin.ai_usage u WHERE strpos(to_jsonb(u)::text, @marker) > 0)
                     + (SELECT count(*) FROM admin.audit e WHERE strpos(to_jsonb(e)::text, @marker) > 0)
                     + (SELECT count(*) FROM admin.setting s WHERE strpos(to_jsonb(s)::text, @marker) > 0)
                     + (SELECT count(*) FROM narration.narration_record n WHERE strpos(to_jsonb(n)::text, @marker) > 0)
                """, secret));
        }

        Assert.Equal(0L, await ScalarAsync("SELECT count(*) FROM admin.credential WHERE kind IN ('anthropic', 'openai-compatible')"));
    }

    [Fact]
    public async Task My_key_is_write_only_validated_and_mine_to_replace_and_remove()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await Send(null, HttpMethod.Get, "/api/v1/me/ai", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Send(null, HttpMethod.Put, "/api/v1/me/ai/key", new { key = KeyA })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Send(null, HttpMethod.Delete, "/api/v1/me/ai/key", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Send(null, HttpMethod.Put, "/api/v1/me/ai/cap", new { monthlyCapEur = 1m })).StatusCode);

        var subject = "form-" + Guid.NewGuid();
        var me = TestTokens.User(subject);
        using var first = await Send(me, HttpMethod.Get, "/api/v1/me/ai", null);
        Assert.Equal("no-store", first.Headers.CacheControl?.ToString());
        var empty = await Read(first);
        Assert.Equal(("anthropic", "not_set", 5m, true, "own-ai-key-v1"), (empty.GetProperty("provider").GetString(),
            empty.GetProperty("key").GetProperty("state").GetString(), empty.GetProperty("monthlyCapEur").GetDecimal(),
            empty.GetProperty("capIsDefault").GetBoolean(), empty.GetProperty("rule").GetString()));
        Assert.Equal(0m, empty.GetProperty("spentEur").GetDecimal());

        foreach (var bad in new object?[] { "", "   ", "two words", "tab\tinside", new string('k', 501), "sléutel-met-é", null })
        {
            using var invalid = await Send(me, HttpMethod.Put, "/api/v1/me/ai/key", new { key = bad });
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
            var problem = await invalid.Content.ReadAsStringAsync();
            Assert.Contains("\"key\"", problem, StringComparison.Ordinal);
            if (bad is string { Length: > 3 } text) Assert.DoesNotContain(text, problem, StringComparison.Ordinal);
        }

        using var saved = await Send(me, HttpMethod.Put, "/api/v1/me/ai/key", new { key = "  " + KeyA + "\n" });
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        Assert.Equal("no-store", saved.Headers.CacheControl?.ToString());
        var savedText = await saved.Content.ReadAsStringAsync();
        Assert.DoesNotContain(KeyA, savedText, StringComparison.Ordinal);
        Assert.DoesNotContain("USER-A-ONLY", savedText, StringComparison.Ordinal);
        var key = JsonElement.Parse(savedText).GetProperty("key");
        Assert.Equal(("usable", "AAAA", JsonValueKind.String), (key.GetProperty("state").GetString(), key.GetProperty("hint").GetString(), key.GetProperty("setAt").ValueKind));
        Assert.Equal(["hint", "setAt", "state"], key.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));

        // Somebody else sees none of it.
        var other = await Read(await Send(TestTokens.User("form-other-" + Guid.NewGuid()), HttpMethod.Get, "/api/v1/me/ai", null));
        Assert.Equal("not_set", other.GetProperty("key").GetProperty("state").GetString());
        Assert.Equal(JsonValueKind.Null, other.GetProperty("key").GetProperty("hint").ValueKind);

        // Replace, then remove; removing twice is fine.
        var replaced = await Read(await Send(me, HttpMethod.Put, "/api/v1/me/ai/key", new { key = KeyB }));
        Assert.Equal("BBBB", replaced.GetProperty("key").GetProperty("hint").GetString());
        Assert.Equal(1L, await ScalarAsync($"SELECT count(*) FROM personal.ai_key k JOIN personal.user_account u ON u.id = k.owner_id WHERE u.subject = '{subject}'"));
        var removed = await Read(await Send(me, HttpMethod.Delete, "/api/v1/me/ai/key", null));
        Assert.Equal("not_set", removed.GetProperty("key").GetProperty("state").GetString());
        Assert.Equal(HttpStatusCode.OK, (await Send(me, HttpMethod.Delete, "/api/v1/me/ai/key", null)).StatusCode);
        Assert.Equal(0L, await ScalarAsync($"SELECT count(*) FROM personal.ai_key k JOIN personal.user_account u ON u.id = k.owner_id WHERE u.subject = '{subject}'"));

        // The administrator's audit log knows nothing of it: no entry names the user or a key (D-57: the row's own dates are the record).
        var audit = await (await Send(TestTokens.Admin(), HttpMethod.Get, "/api/v1/admin/audit?limit=200", null)).Content.ReadAsStringAsync();
        Assert.DoesNotContain(subject, audit, StringComparison.Ordinal);
        Assert.DoesNotContain(_factory.Logs, line => line.Contains("USER-A-ONLY", StringComparison.Ordinal) || line.Contains("USER-B-ONLY", StringComparison.Ordinal));

        foreach (var path in new[] { "/api/v1/me/ai/key", "/api/v1/me/ai/cap" })
        {
            var endpoint = _factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
                .Single(e => e.RoutePattern.RawText == path && e.Metadata.GetMetadata<Microsoft.AspNetCore.Routing.HttpMethodMetadata>()!.HttpMethods.Contains("PUT"));
            Assert.Equal(4096, endpoint.Metadata.GetMetadata<Microsoft.AspNetCore.Http.Metadata.IRequestSizeLimitMetadata>()?.MaxRequestBodySize);
        }
    }

    [Fact]
    public async Task My_cap_and_my_usage_are_mine_alone()
    {
        var target = await TwoHopNeighbourAsync();
        var me = TestTokens.User("spender-" + Guid.NewGuid());
        var other = TestTokens.User("saver-" + Guid.NewGuid());
        await Send(me, HttpMethod.Put, "/api/v1/me/ai/key", new { key = KeyA });
        await Send(other, HttpMethod.Put, "/api/v1/me/ai/key", new { key = KeyB });

        foreach (var bad in new[] { -1m, 1000.01m, 1.234m })
        {
            using var invalid = await Send(me, HttpMethod.Put, "/api/v1/me/ai/cap", new { monthlyCapEur = bad });
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
            Assert.Contains("monthlyCapEur", await invalid.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }

        var capped = await Read(await Send(me, HttpMethod.Put, "/api/v1/me/ai/cap", new { monthlyCapEur = 12.5m }));
        Assert.Equal((12.5m, false), (capped.GetProperty("monthlyCapEur").GetDecimal(), capped.GetProperty("capIsDefault").GetBoolean()));

        Assert.Equal("start", (await Narrate($"from={KingsX}&to={target}&maxHops=4&types=member_of,side_project,collaboration", me))[0].Event);
        var mine = await Read(await Send(me, HttpMethod.Get, "/api/v1/me/ai", null));
        Assert.True(mine.GetProperty("spentEur").GetDecimal() > 0);
        // One line per kind of call, also when it is still zero.
        Assert.Equal(["path", "query"], mine.GetProperty("usage").EnumerateArray().Select(l => l.GetProperty("kind").GetString()));
        var line = mine.GetProperty("usage")[0];
        Assert.Equal((1, 1, 1200L, 300L), (line.GetProperty("callsToday").GetInt32(),
            line.GetProperty("callsThisMonth").GetInt32(), line.GetProperty("inputTokens").GetInt64(), line.GetProperty("outputTokens").GetInt64()));
        Assert.Equal(mine.GetProperty("spentEur").GetDecimal(), line.GetProperty("costEur").GetDecimal());
        Assert.Equal(0, mine.GetProperty("usage")[1].GetProperty("callsThisMonth").GetInt32());

        var theirs = await Read(await Send(other, HttpMethod.Get, "/api/v1/me/ai", null));
        Assert.Equal((0m, 5m, true), (theirs.GetProperty("spentEur").GetDecimal(), theirs.GetProperty("monthlyCapEur").GetDecimal(), theirs.GetProperty("capIsDefault").GetBoolean()));
        Assert.All(theirs.GetProperty("usage").EnumerateArray(), l => Assert.Equal(0, l.GetProperty("callsThisMonth").GetInt32()));
    }

    [Fact]
    public async Task A_key_the_provider_refuses_says_so_costs_nothing_and_is_not_echoed()
    {
        var target = await TwoHopNeighbourAsync();
        var subject = "refused-" + Guid.NewGuid();
        var me = TestTokens.User(subject);
        await Send(me, HttpMethod.Put, "/api/v1/me/ai/key", new { key = RefusedKey });

        var events = await Narrate($"from={KingsX}&to={target}&maxHops=3&types=member_of,side_project,collaboration", me);

        Assert.Equal("key_refused", events[^1].Data.GetProperty("code").GetString());
        Assert.DoesNotContain(events, e => e.Data.GetRawText().Contains("REVOKED", StringComparison.Ordinal));
        using (var question = await Send(me, HttpMethod.Post, "/api/v1/query", new { question = "anything" }))
        {
            Assert.Equal(HttpStatusCode.Conflict, question.StatusCode);
            var text = await question.Content.ReadAsStringAsync();
            Assert.Contains("key_refused", text, StringComparison.Ordinal);
            Assert.DoesNotContain("REVOKED", text, StringComparison.Ordinal);
        }

        await using var scope = _factory.Services.CreateAsyncScope();
        var rows = await scope.ServiceProvider.GetRequiredService<AdminDbContext>().AiUsage.AsNoTracking().Where(r => r.Bucket == "user:" + subject).ToListAsync();
        Assert.Equal(2, rows.Count);
        Assert.All(rows, r => Assert.Equal(("settled", 0m), (r.Status, r.CostEur)));
        Assert.DoesNotContain(_factory.Logs, line => line.Contains("REVOKED-AT-PROVIDER", StringComparison.Ordinal));
    }

    [Fact]
    public async Task After_the_administrator_changes_the_provider_address_my_key_is_not_sent_there_until_I_enter_one_again()
    {
        var target = await TwoHopNeighbourAsync();
        var me = TestTokens.User("moved-" + Guid.NewGuid());
        await Send(me, HttpMethod.Put, "/api/v1/me/ai/key", new { key = KeyA });
        await Send(me, HttpMethod.Put, "/api/v1/me/consents/notes", null);
        Assert.True((await Read(await Send(me, HttpMethod.Get, "/api/v1/me/consents", null))).GetProperty("ownKeyUsable").GetBoolean());
        var admin = TestTokens.Admin();
        var before = await Read(await Send(admin, HttpMethod.Get, "/api/v1/admin/settings", null));
        await PutSettings(admin, before, "openai-compatible", "http://localhost:11434/v1");
        try
        {
            var sent = Sent().Count;
            var state = await Read(await Send(me, HttpMethod.Get, "/api/v1/me/ai", null));
            Assert.Equal(("other_endpoint", "openai-compatible", "http://localhost:11434/v1"), (state.GetProperty("key").GetProperty("state").GetString(),
                state.GetProperty("provider").GetString(), state.GetProperty("baseUrl").GetString()));
            Assert.False((await Read(await Send(me, HttpMethod.Get, "/api/v1/me/consents", null))).GetProperty("ownKeyUsable").GetBoolean());

            var events = await Narrate($"from={KingsX}&to={target}&maxHops=2&types=member_of,side_project,collaboration", me);
            Assert.Equal("key_other_endpoint", Assert.Single(events).Data.GetProperty("code").GetString());
            using (var question = await Send(me, HttpMethod.Post, "/api/v1/query", new { question = "anything" }))
            {
                Assert.Equal(HttpStatusCode.Conflict, question.StatusCode);
                Assert.Equal("key_other_endpoint", (await Read(question)).GetProperty("code").GetString());
            }

            Assert.Equal(sent, Sent().Count);

            // Entered again, it is a key for the new address and goes there — and only there.
            await Send(me, HttpMethod.Put, "/api/v1/me/ai/key", new { key = "key-for-the-local-model" });
            Assert.Equal("start", (await Narrate($"from={KingsX}&to={target}&maxHops=2&types=member_of,side_project,collaboration", me))[0].Event);
            var call = Assert.Single(Sent().Skip(sent));
            Assert.Equal(("http://localhost:11434/v1/chat/completions", "Bearer key-for-the-local-model"), (call.Uri, call.Headers["Authorization"]));
        }
        finally
        {
            await PutSettings(admin, await Read(await Send(admin, HttpMethod.Get, "/api/v1/admin/settings", null)), "anthropic", null,
                before.GetProperty("narrationModel").GetString());
        }

        // Back on the first provider, the key entered for the other address is not used here either.
        Assert.Equal("other_endpoint", (await Read(await Send(me, HttpMethod.Get, "/api/v1/me/ai", null))).GetProperty("key").GetProperty("state").GetString());
    }

    private List<LanguageModelAdapterTests.SentRequest> Sent()
    {
        lock (_provider.Requests) return [.. _provider.Requests];
    }

    /// <summary>The stubbed provider: refuses one key, answers a question with a query, and narrates every hop of the route it is given.</summary>
    private static HttpResponseMessage Answer(HttpRequestMessage request)
    {
        if (request.Headers.Authorization?.Parameter == RefusedKey)
        {
            return new HttpResponseMessage(HttpStatusCode.Unauthorized)
            {
                Content = new StringContent("""{"type":"error","error":{"type":"authentication_error","message":"invalid x-api-key """ + RefusedKey + "\"}}",
                    System.Text.Encoding.UTF8, "application/json"),
            };
        }

        var body = request.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
        using var json = JsonDocument.Parse(body);
        var prompt = string.Concat(json.RootElement.GetProperty("messages").EnumerateArray().Select(m =>
            m.GetProperty("content").ValueKind == JsonValueKind.String
                ? m.GetProperty("content").GetString()
                : string.Concat(m.GetProperty("content").EnumerateArray().Select(c => c.TryGetProperty("text", out var t) ? t.GetString() : ""))));
        var start = prompt.IndexOf("<route>\n", StringComparison.Ordinal);
        string answer;
        if (start < 0)
        {
            answer = """{"outcome":"cannot_express","query":null,"reason":"not in the catalogue"}""";
        }
        else
        {
            using var route = JsonDocument.Parse(prompt[(start + 8)..prompt.IndexOf("\n</route>", StringComparison.Ordinal)]);
            answer = JsonSerializer.Serialize(new
            {
                schemaVersion = "1.0",
                segments = route.RootElement.GetProperty("hops").EnumerateArray().Select(h => new
                {
                    hopIndex = h.GetProperty("hopIndex").GetInt32(),
                    text = $"{h.GetProperty("from").GetString()} and {h.GetProperty("to").GetString()} ({h.GetProperty("type").GetString()}).",
                    evidenceRelationIds = new[] { h.GetProperty("relationId").GetString()! },
                }),
            });
        }

        return LanguageModelAdapterTests.Sse(request.RequestUri!.Host == "anthropic.stub"
            ? LanguageModelAdapterTests.AnthropicStream("end_turn", answer)
            : LanguageModelAdapterTests.OpenAiStream("stop", answer));
    }

    private sealed record Sse(string Event, JsonElement Data);

    private async Task<List<Sse>> Narrate(string query, string? token)
    {
        using var response = await Send(token, HttpMethod.Get, "/api/v1/narration/path?" + query, null);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var text = await response.Content.ReadAsStringAsync();
        _answers.Enqueue(text);
        var events = new List<Sse>();
        foreach (var block in text.Replace("\r\n", "\n", StringComparison.Ordinal).Split("\n\n", StringSplitOptions.RemoveEmptyEntries))
        {
            var lines = block.Split('\n');
            events.Add(new Sse(lines.Single(l => l.StartsWith("event: ", StringComparison.Ordinal))[7..],
                JsonElement.Parse(string.Join("\n", lines.Where(l => l.StartsWith("data: ", StringComparison.Ordinal)).Select(l => l[6..])))));
        }

        return events;
    }

    private async Task<HttpResponseMessage> Send(string? token, HttpMethod method, string path, object? body)
    {
        using var request = new HttpRequestMessage(method, new Uri(path, UriKind.Relative));
        if (token is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body is not null) request.Content = JsonContent.Create(body, options: Web);
        return await _client.SendAsync(request);
    }

    private async Task<JsonElement> Read(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync();
        _answers.Enqueue(text);
        Assert.True(response.IsSuccessStatusCode || (int)response.StatusCode is 401 or 409, $"{(int)response.StatusCode}: {text}");
        return JsonElement.Parse(text);
    }

    private async Task PutSettings(string admin, JsonElement current, string provider, string? baseUrl, string? narrationModel = null)
    {
        using var response = await Send(admin, HttpMethod.Put, "/api/v1/admin/settings", new
        {
            provider,
            narrationModel = narrationModel ?? current.GetProperty("narrationModel").GetString(),
            queryModel = current.GetProperty("queryModel").GetString(),
            openAiCompatibleBaseUrl = baseUrl,
            narrationsPerUserPerDay = current.GetProperty("narrationsPerUserPerDay").GetInt32(),
            queriesPerUserPerDay = current.GetProperty("queriesPerUserPerDay").GetInt32(),
            version = current.GetProperty("version").GetInt32(),
        });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private async Task<string> TwoHopNeighbourAsync()
    {
        using var response = await Send(TestTokens.User("own-key-reader"), HttpMethod.Get, $"/api/v1/artists/{KingsX}/neighborhood?depth=2&limit=200", null);
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        var direct = body.GetProperty("edges").EnumerateArray()
            .Select(e => (e.GetProperty("from").GetString(), e.GetProperty("to").GetString()))
            .Where(e => e.Item1 == KingsX || e.Item2 == KingsX)
            .SelectMany(e => new[] { e.Item1, e.Item2 }).ToHashSet();
        return body.GetProperty("nodes").EnumerateArray().Select(n => n.GetProperty("mbid").GetString()!)
            .Where(m => !direct.Contains(m)).Order(StringComparer.Ordinal).ToList()[0];
    }

    private async Task<long> ScalarAsync(string sql, string? marker = null)
    {
        await using var connection = await _factory.Services.GetRequiredService<Npgsql.NpgsqlDataSource>().OpenConnectionAsync();
        await using var command = new Npgsql.NpgsqlCommand(sql, connection);
        if (marker is not null) command.Parameters.AddWithValue("marker", marker);
        return Convert.ToInt64(await command.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture);
    }
}
