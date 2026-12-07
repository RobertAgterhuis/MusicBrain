using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Sonstellation.Application.Ops;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Ops;

namespace Sonstellation.Integration.Tests;

/// <summary>Slices 4.3 and 4.4: the admin data-status, data-update, check and maintenance endpoints — AdminOnly, audited, 409 while a chain runs, 422 on a short disk.</summary>
[Trait("Category", "Docker")]
public sealed class OpsApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    public static TheoryData<string, string> Endpoints => new()
    {
        { "GET", "/api/v1/admin/data-status" },
        { "POST", "/api/v1/admin/data-updates" },
        { "POST", "/api/v1/admin/data-status/check" },
        { "GET", "/api/v1/admin/database" },
        { "POST", "/api/v1/admin/database/maintenance" },
    };

    private IOpsStatusStore Status => factory.Database.Services.GetRequiredService<IOpsStatusStore>();

    [Theory]
    [MemberData(nameof(Endpoints))]
    public async Task Anonymous_callers_get_401_and_users_without_the_admin_role_403(string method, string path)
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await Send(null, method, path, "{\"sources\":[\"discogs\"]}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(TestTokens.User(), method, path, "{\"sources\":[\"discogs\"]}")).StatusCode);
    }

    [Fact]
    public async Task Status_estimate_update_and_the_busy_and_disk_refusals()
    {
        await ResetAsync();
        // The fixture's Discogs import is installed; a newer month is published.
        await Status.SaveSourceCheckAsync(new SourceCheck(DataSource.Discogs, "20991201", 10L << 30, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, null),
            CancellationToken.None);

        // By default the estimate is for every source with an update available; without a probe it cannot decide.
        var status = await GetJsonAsync("/api/v1/admin/data-status");
        var discogs = status.GetProperty("sources").EnumerateArray().Single(s => s.GetProperty("source").GetString() == "discogs");
        Assert.Equal(("update_available", "20991201", 10L << 30), (discogs.GetProperty("advice").GetString(),
            discogs.GetProperty("availableVersion").GetString(), discogs.GetProperty("availableBytes").GetInt64()));
        var estimate = status.GetProperty("estimate");
        Assert.Equal(["discogs"], estimate.GetProperty("sources").EnumerateArray().Select(e => e.GetString()));
        Assert.Equal((10L << 30, JsonValueKind.Null), (estimate.GetProperty("downloadBytes").GetInt64(), estimate.GetProperty("fits").ValueKind));
        Assert.Equal(JsonValueKind.Null, status.GetProperty("disk").ValueKind);

        // Chosen explicitly: a source without a known size gives no estimate.
        Assert.Equal(JsonValueKind.Null, (await GetJsonAsync("/api/v1/admin/data-status?sources=musicbrainz,discogs")).GetProperty("estimate")
            .GetProperty("downloadBytes").ValueKind);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(TestTokens.Admin(), "GET", "/api/v1/admin/data-status?sources=spotify")).StatusCode);

        // A fresh probe with too little room: 422 with the shortfall, nothing enqueued, nothing audited.
        await Status.SaveDiskProbeAsync(new DiskProbe(DateTimeOffset.UtcNow, 1L << 30, 100L << 30, null, null, true, false), "w", CancellationToken.None);
        var shortDisk = await Send(TestTokens.Admin(), "POST", "/api/v1/admin/data-updates", "{\"sources\":[\"discogs\"]}");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, shortDisk.StatusCode);
        Assert.Equal("application/problem+json", shortDisk.Content.Headers.ContentType?.MediaType);
        var problem = JsonElement.Parse(await shortDisk.Content.ReadAsStringAsync());
        Assert.Equal((422, "Not enough free disk for this update."), (problem.GetProperty("status").GetInt32(), problem.GetProperty("title").GetString()));
        Assert.Equal((1L << 30, "shared"), (problem.GetProperty("freeBytes").GetInt64(), problem.GetProperty("disk").GetString()));
        Assert.True(problem.GetProperty("requiredBytes").GetInt64() > 10L << 30);
        Assert.Equal(0, await factory.Database.ScalarAsync<int>("SELECT count(*)::int FROM ops.job"));

        // Room enough: 202 with the chain, audited with the sources.
        await Status.SaveDiskProbeAsync(new DiskProbe(DateTimeOffset.UtcNow, 500L << 30, 1000L << 30, null, null, true, false), "w", CancellationToken.None);
        var accepted = await Send(TestTokens.Admin(), "POST", "/api/v1/admin/data-updates", "{\"sources\":[\"discogs\",\"discogs\"]}");
        Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
        var chainId = JsonElement.Parse(await accepted.Content.ReadAsStringAsync()).GetProperty("chainId").GetGuid();
        Assert.Equal(["download", "import", "maintenance"], await QueryStringsAsync(
            $"SELECT kind FROM ops.job WHERE chain_id = '{chainId}' ORDER BY chain_order"));
        Assert.Equal(1, await factory.Database.ScalarAsync<int>(
            "SELECT count(*)::int FROM admin.audit WHERE action = 'DataUpdateRequested' AND target = 'sources:discogs' AND new_value IS NULL"));

        var running = await GetJsonAsync("/api/v1/admin/data-status");
        Assert.True(running.GetProperty("chainRunning").GetBoolean());
        Assert.Equal(chainId, running.GetProperty("chain").GetProperty("chainId").GetGuid());

        // One chain at a time, for all three actions.
        Assert.Equal(HttpStatusCode.Conflict, (await Send(TestTokens.Admin(), "POST", "/api/v1/admin/data-updates", "{\"sources\":[\"discogs\"]}")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Send(TestTokens.Admin(), "POST", "/api/v1/admin/data-status/check")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Send(TestTokens.Admin(), "POST", "/api/v1/admin/database/maintenance")).StatusCode);
    }

    // Review 4.3/4.4, L3: the contract names the 409 and the typed 422 of the three actions.
    [Fact]
    public async Task The_contract_documents_the_refusals_of_the_three_actions()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "global.json"))) root = root.Parent;
        var contract = JsonElement.Parse(await File.ReadAllTextAsync(Path.Combine(root!.FullName, "contracts", "openapi.json")));
        var paths = contract.GetProperty("paths");
        foreach (var path in new[] { "/api/v1/admin/data-updates", "/api/v1/admin/data-status/check", "/api/v1/admin/database/maintenance" })
        {
            var conflict = paths.GetProperty(path).GetProperty("post").GetProperty("responses").GetProperty("409");
            Assert.EndsWith("/ProblemDetails", conflict.GetProperty("content").GetProperty("application/problem+json").GetProperty("schema")
                .GetProperty("$ref").GetString(), StringComparison.Ordinal);
        }

        var shortDisk = paths.GetProperty("/api/v1/admin/data-updates").GetProperty("post").GetProperty("responses").GetProperty("422")
            .GetProperty("content").GetProperty("application/problem+json").GetProperty("schema").GetProperty("$ref").GetString()!;
        var schema = contract.GetProperty("components").GetProperty("schemas").GetProperty(shortDisk[(shortDisk.LastIndexOf('/') + 1)..]);
        Assert.Equal(["detail", "disk", "freeBytes", "requiredBytes", "status", "title"],
            schema.GetProperty("required").EnumerateArray().Select(e => e.GetString()).Order(StringComparer.Ordinal));
        Assert.Contains("update-check", contract.GetProperty("components").GetProperty("schemas").GetProperty("JobDto").GetProperty("description").GetString(),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_delete_guard_is_lifted_only_after_a_refused_import_of_that_source()
    {
        await ResetAsync();
        await Status.SaveDiskProbeAsync(new DiskProbe(DateTimeOffset.UtcNow, 500L << 30, 1000L << 30, null, null, true, false), "w", CancellationToken.None);
        await Status.SaveSourceCheckAsync(new SourceCheck(DataSource.Discogs, "20261201", 1L << 20, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, null),
            CancellationToken.None);
        const string Lift = "{\"sources\":[\"discogs\"],\"allowLargeDelete\":true}";
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(TestTokens.Admin(), "POST", "/api/v1/admin/data-updates", Lift)).StatusCode);

        await factory.Database.ScalarAsync<int>("""
            WITH i AS (INSERT INTO ops.job (id, chain_id, chain_order, kind, source, state, completed_steps, bytes_done, rows, attempt, requested_by,
                created_at, payload)
              VALUES (gen_random_uuid(), gen_random_uuid(), 1, 'import', 'discogs', 'queued', '{}', 0, 0, 0, 't', now(), '{}')
              RETURNING id)
            SELECT count(*)::int FROM i
            """);
        await factory.Database.ScalarAsync<int>(
            "WITH u AS (UPDATE ops.job SET state = 'failed', error_code = 'delete_guard', started_at = now(), finished_at = now(), result = '{\"refusedVersion\":\"20261101\"}' RETURNING 1) SELECT count(*)::int FROM u");
        var status = await GetJsonAsync("/api/v1/admin/data-status");
        Assert.Equal([("discogs", "20261101")], status.GetProperty("guardFailures").EnumerateArray()
            .Select(e => (e.GetProperty("source").GetString()!, e.GetProperty("version").GetString()!)));
        Assert.Equal("delete_guard", status.GetProperty("sources").EnumerateArray()
            .Single(s => s.GetProperty("source").GetString() == "discogs").GetProperty("lastImportError").GetString());

        // MusicBrainz was not refused: lifting it is still refused.
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(TestTokens.Admin(), "POST", "/api/v1/admin/data-updates",
            "{\"sources\":[\"musicbrainz\"],\"allowLargeDelete\":true}")).StatusCode);
        var accepted = await Send(TestTokens.Admin(), "POST", "/api/v1/admin/data-updates", Lift);
        Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
        var chainId = JsonElement.Parse(await accepted.Content.ReadAsStringAsync()).GetProperty("chainId").GetGuid();
        // Bound to the refused release (20261101), not to the newest published one (20261201).
        Assert.Equal(["||", "true|20261101|", "||"], await QueryStringsAsync($"""
            SELECT concat_ws('|', coalesce(payload->>'allowLargeDelete', ''), coalesce(payload->>'forVersion', ''), '')
            FROM ops.job WHERE chain_id = '{chainId}' ORDER BY chain_order
            """));
        Assert.Equal(1, await factory.Database.ScalarAsync<int>(
            "SELECT count(*)::int FROM admin.audit WHERE action = 'DataUpdateRequested' AND new_value = 'allow-large-delete:discogs@20261101'"));
    }

    [Fact]
    public async Task Check_now_and_maintenance_now_enqueue_a_chain_of_one_and_are_audited()
    {
        await ResetAsync();
        var check = await Send(TestTokens.Admin(), "POST", "/api/v1/admin/data-status/check");
        Assert.Equal(HttpStatusCode.Accepted, check.StatusCode);
        Assert.Equal(["update-check"], await QueryStringsAsync("SELECT kind FROM ops.job"));
        Assert.Equal(1, await factory.Database.ScalarAsync<int>("SELECT count(*)::int FROM admin.audit WHERE action = 'UpdateCheckRequested'"));

        await factory.Database.ScalarAsync<int>(
            "WITH u AS (UPDATE ops.job SET state = 'succeeded', started_at = now(), finished_at = now() RETURNING 1) SELECT count(*)::int FROM u");
        Assert.NotEqual(JsonValueKind.Null, (await GetJsonAsync("/api/v1/admin/data-status")).GetProperty("lastCheckAt").ValueKind);

        Assert.Equal(HttpStatusCode.Accepted, (await Send(TestTokens.Admin(), "POST", "/api/v1/admin/database/maintenance")).StatusCode);
        Assert.Equal(1, await factory.Database.ScalarAsync<int>("SELECT count(*)::int FROM ops.job WHERE kind = 'maintenance' AND state = 'queued'"));
        Assert.Equal(1, await factory.Database.ScalarAsync<int>("SELECT count(*)::int FROM admin.audit WHERE action = 'MaintenanceRequested'"));

        // The last finished maintenance run and its report.
        var report = new MaintenanceReport(Domain.Ops.MaintenanceRules.Version, 30, 64L << 20, ["catalog.x_ccnew"], 12, 40,
            [new RebuiltIndex("catalog.ix_a", 100L << 20, 40L << 20, 60L << 20)], [], 1234, 5L << 30, 5L << 30)
        {
            Warnings = [new MaintenanceWarning(MaintenanceWarningCodes.SuspectIndexName, "catalog.y_ccnew"), new MaintenanceWarning(MaintenanceWarningCodes.DatabaseDiskUnknown, null)],
        };
        await factory.Database.ScalarAsync<int>($"""
            WITH u AS (UPDATE ops.job SET state = 'succeeded', started_at = now(), finished_at = now(), result = '{report.ToJson()}'
              WHERE kind = 'maintenance' RETURNING 1) SELECT count(*)::int FROM u
            """);
        var database = await GetJsonAsync("/api/v1/admin/database");
        Assert.True(database.GetProperty("databaseBytes").GetInt64() > 0);
        Assert.False(database.GetProperty("chainRunning").GetBoolean());
        var last = database.GetProperty("lastMaintenance");
        Assert.Equal(("succeeded", 12, 1234L), (last.GetProperty("state").GetString(), last.GetProperty("tablesVacuumed").GetInt32(),
            last.GetProperty("durationMilliseconds").GetInt64()));
        Assert.Equal("catalog.ix_a", last.GetProperty("rebuilt")[0].GetProperty("index").GetString());
        Assert.Equal(["catalog.x_ccnew"], last.GetProperty("droppedLeftovers").EnumerateArray().Select(e => e.GetString()));
        Assert.Equal([("suspect_index_name", "catalog.y_ccnew"), ("database_disk_unknown", null)], last.GetProperty("warnings").EnumerateArray()
            .Select(e => (e.GetProperty("code").GetString()!, e.GetProperty("subject").GetString())));
    }

    [Fact]
    public async Task An_update_needs_a_known_source_list()
    {
        foreach (var body in new[] { "{\"sources\":[]}", "{\"sources\":[\"spotify\"]}", "{\"sources\":[\"discogs\",\"x\",\"y\",\"z\"]}" })
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await Send(TestTokens.Admin(), "POST", "/api/v1/admin/data-updates", body)).StatusCode);
        }
    }

    private async Task ResetAsync() => await factory.Database.ScalarAsync<int>("""
        WITH a AS (DELETE FROM ops.job RETURNING 1), b AS (DELETE FROM ops.source_status RETURNING 1), c AS (DELETE FROM ops.disk_probe RETURNING 1),
             d AS (DELETE FROM admin.audit WHERE action IN ('DataUpdateRequested', 'UpdateCheckRequested', 'MaintenanceRequested') RETURNING 1)
        SELECT (SELECT count(*) FROM a)::int + (SELECT count(*) FROM b)::int + (SELECT count(*) FROM c)::int + (SELECT count(*) FROM d)::int
        """);

    private async Task<List<string>> QueryStringsAsync(string sql)
    {
        await using var connection = new Npgsql.NpgsqlConnection(factory.Database.ConnectionString);
        await connection.OpenAsync();
        await using var command = new Npgsql.NpgsqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync();
        var values = new List<string>();
        while (await reader.ReadAsync()) values.Add(reader.GetString(0));
        return values;
    }

    private async Task<JsonElement> GetJsonAsync(string path)
    {
        var response = await Send(TestTokens.Admin(), "GET", path);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        return JsonElement.Parse(await response.Content.ReadAsStringAsync());
    }

    private async Task<HttpResponseMessage> Send(string? token, string method, string path, string? json = null)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), new Uri(path, UriKind.Relative));
        if (token is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (method == "POST") request.Content = new StringContent(json ?? "", Encoding.UTF8, "application/json");
        return await factory.CreateClient().SendAsync(request);
    }
}
