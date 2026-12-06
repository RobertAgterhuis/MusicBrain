using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Sonstellation.Infrastructure.Admin;

namespace Sonstellation.Integration.Tests;

/// <summary>NFR-06 / D-42 end to end: download my data, delete my account (repeatable, AI usage made anonymous), the administrators' queue.</summary>
public sealed class PersonalDataApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string KingsX = "c8f5272e-8a94-4807-9099-70181e92fc46";
    private const string Melvins = "9ccfbc94-a4f4-42f7-b6f5-d903ab77cccb";

    [Fact]
    public async Task My_data_downloads_as_every_table_my_notes_as_markdown_and_my_ai_usage_only()
    {
        var subject = "export-" + Guid.NewGuid();
        var me = TestTokens.User(subject);
        var other = TestTokens.User("other-" + Guid.NewGuid());
        Assert.Equal(HttpStatusCode.Created, (await Send(me, "POST", "/api/v1/me/maps", new { name = "Mine", artists = new[] { KingsX, Melvins } })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Send(me, "PUT", $"/api/v1/me/notes/artist/{KingsX}", new { body = "Gretchen *goes* to Nebraska." })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Send(other, "PUT", $"/api/v1/me/notes/artist/{KingsX}", new { body = "someone else's secret" })).StatusCode);
        await AddUsageAsync("user:" + subject);
        await AddUsageAsync("user:somebody-else");

        using var response = await Send(me, "POST", "/api/v1/me/export");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("sonstellation-my-data.zip", response.Content.Headers.ContentDisposition?.FileName?.Trim('"'));
        Assert.Contains("no-store", response.Headers.CacheControl?.ToString() ?? "", StringComparison.Ordinal);
        using var zip = new ZipArchive(new MemoryStream(await response.Content.ReadAsByteArrayAsync()));
        var files = zip.Entries.ToDictionary(e => e.FullName, e => new StreamReader(e.Open()).ReadToEnd());

        Assert.Equal("sonstellation-my-data/README.md", zip.Entries[0].FullName);
        foreach (var table in new[] { "user_account", "map", "map_node", "note", "note_version", "trail", "trail_step", "tag", "artist_tag", "favourite", "personal_link" })
        {
            Assert.True(files.ContainsKey($"sonstellation-my-data/tables/{table}.json"), table);
        }

        Assert.Equal("Gretchen *goes* to Nebraska.\n", files[$"sonstellation-my-data/notes/artist--{KingsX}.md"]);
        Assert.Contains("\"name\": \"Mine\"", files["sonstellation-my-data/tables/map.json"], StringComparison.Ordinal);
        Assert.DoesNotContain(files.Values, f => f.Contains("someone else's secret", StringComparison.Ordinal));
        using var usage = JsonDocument.Parse(files["sonstellation-my-data/ai-usage.json"]);
        Assert.Equal(1, usage.RootElement.GetArrayLength());
        Assert.Equal("narration", usage.RootElement[0].GetProperty("kind").GetString());
        Assert.Contains("issuer and subject only", files["sonstellation-my-data/README.md"], StringComparison.Ordinal);
    }

    [Fact]
    public async Task Deleting_my_account_removes_my_rows_and_queues_the_sign_in_account_and_resolving_clears_what_came_after()
    {
        var subject = "leaver-" + Guid.NewGuid();
        var me = TestTokens.User(subject);
        var firstId = (await (await Send(me, "GET", "/api/v1/me")).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.Created, (await Send(me, "POST", "/api/v1/me/maps", new { name = "Gone soon", artists = new[] { KingsX } })).StatusCode);
        var usageId = await AddUsageAsync("user:" + subject);

        Assert.Equal(HttpStatusCode.NoContent, (await Send(me, "DELETE", "/api/v1/me")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Send(me, "DELETE", "/api/v1/me")).StatusCode);
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AdminDbContext>();
            Assert.Equal("user:" + subject, (await db.AiUsage.AsNoTracking().SingleAsync(u => u.RequestId == usageId)).Bucket);
            Assert.Equal(1, await db.AccountDeletions.CountAsync(d => d.Subject == subject));
        }

        // Signed in again before the administrator acted: a new, empty account (nothing came back) whose data and usage go on resolve.
        var again = await (await Send(me, "GET", "/api/v1/me")).Content.ReadFromJsonAsync<JsonElement>();
        Assert.NotEqual(firstId, again.GetProperty("id").GetGuid());
        Assert.Empty((await (await Send(me, "GET", "/api/v1/me/maps")).Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray());
        Assert.Equal(HttpStatusCode.Created, (await Send(me, "POST", "/api/v1/me/maps", new { name = "Came after", artists = new[] { KingsX } })).StatusCode);
        var lateUsageId = await AddUsageAsync("user:" + subject);

        var admin = TestTokens.Admin();
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(me, "GET", "/api/v1/admin/account-deletions")).StatusCode);
        var pending = await (await Send(admin, "GET", "/api/v1/admin/account-deletions")).Content.ReadFromJsonAsync<JsonElement>();
        var entry = pending.EnumerateArray().Single(e => e.GetProperty("subject").GetString() == subject);
        Assert.Equal(TestTokens.Issuer, entry.GetProperty("issuer").GetString());
        var deletionId = entry.GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.NoContent, (await Send(admin, "DELETE", $"/api/v1/admin/account-deletions/{deletionId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Send(admin, "DELETE", $"/api/v1/admin/account-deletions/{deletionId}")).StatusCode);
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AdminDbContext>();
            var buckets = await db.AiUsage.AsNoTracking().Where(u => u.RequestId == usageId || u.RequestId == lateUsageId).Select(u => u.Bucket).ToListAsync();
            Assert.Equal([PostgresAccountDeletionStore.DeletedBucket, PostgresAccountDeletionStore.DeletedBucket], buckets);
            Assert.Equal(0, await db.AccountDeletions.CountAsync(d => d.Subject == subject));
            Assert.Equal(0, await db.Database.SqlQuery<int>($"SELECT count(*)::int AS \"Value\" FROM personal.user_account WHERE subject = {subject}").SingleAsync());
        }

        var audit = await (await Send(admin, "GET", "/api/v1/admin/audit?limit=50")).Content.ReadAsStringAsync();
        Assert.Contains("account_deletion_handled", audit, StringComparison.Ordinal);
        Assert.DoesNotContain(subject, audit, StringComparison.Ordinal);

    }

    private async Task<Guid> AddUsageAsync(string bucket)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AdminDbContext>();
        var id = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        db.AiUsage.Add(new AiUsageRow
        {
            RequestId = id,
            Bucket = bucket,
            Day = DateOnly.FromDateTime(now.UtcDateTime),
            Month = now.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture),
            Kind = "narration",
            Model = "claude-sonnet-5-5",
            Status = "settled",
            ReservedEur = 0.01m,
            CostEur = 0.004m,
            InputTokens = 900,
            OutputTokens = 120,
            CreatedAt = now,
            SettledAt = now,
        });
        await db.SaveChangesAsync();
        return id;
    }

    private async Task<HttpResponseMessage> Send(string? token, string method, string path, object? body = null)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), new Uri(path, UriKind.Relative));
        if (token is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body is not null) request.Content = JsonContent.Create(body);
        return await factory.CreateClient().SendAsync(request);
    }
}
