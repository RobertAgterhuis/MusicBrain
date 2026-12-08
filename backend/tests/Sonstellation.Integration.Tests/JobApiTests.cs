using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Ops;

namespace Sonstellation.Integration.Tests;

/// <summary>D-50 / ADR 0018 §6: the admin job endpoints — AdminOnly, list, detail with log, cancel (which only records the request).</summary>
[Trait("Category", "Docker")]
public sealed class JobApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    public static TheoryData<string, string> Endpoints => new()
    {
        { "GET", "/api/v1/admin/jobs" },
        { "GET", $"/api/v1/admin/jobs/{Guid.Empty}" },
        { "POST", $"/api/v1/admin/jobs/{Guid.Empty}/cancel" },
    };

    private IJobQueue Queue => factory.Database.Services.GetRequiredService<IJobQueue>();

    [Theory]
    [MemberData(nameof(Endpoints))]
    public async Task Anonymous_callers_get_401_and_users_without_the_admin_role_403(string method, string path)
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await Send(null, method, path)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(TestTokens.User(), method, path)).StatusCode);
    }

    [Fact]
    public async Task An_admin_lists_chains_reads_a_job_with_its_log_and_asks_to_cancel_it()
    {
        await factory.Database.ScalarAsync<int>("WITH d AS (DELETE FROM ops.job RETURNING 1) SELECT count(*)::int FROM d");
        var chain = (await Queue.EnqueueChainAsync([.. JobChain.Plan([DataSource.Discogs]).Select(p => new NewJob(p, "{}", [9, 9]))], "maintainer",
            CancellationToken.None))!.Value;
        await using (var lease = await Queue.ClaimAsync("w1", TimeSpan.FromMinutes(1), CancellationToken.None))
        {
            await lease!.ReportAsync(new JobProgress("fetch:discogs_20261201_releases.xml.gz", 500, 1000), CancellationToken.None);
            await lease.LogAsync(JobLogLevel.Info, "Downloading discogs_20261201_releases.xml.gz.", CancellationToken.None);
        }

        var list = await Send(TestTokens.Admin(), "GET", "/api/v1/admin/jobs?chains=5");
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        Assert.Equal("no-store", list.Headers.CacheControl?.ToString());
        var chains = JsonElement.Parse(await list.Content.ReadAsStringAsync());
        var first = chains[0];
        Assert.Equal(chain.ToString(), first.GetProperty("chainId").GetString());
        Assert.Equal("running", first.GetProperty("state").GetString());
        var jobs = first.GetProperty("jobs");
        Assert.Equal(["download", "import", "maintenance"], jobs.EnumerateArray().Select(j => j.GetProperty("kind").GetString()));
        Assert.Equal(("discogs", 500L, 1000L), (jobs[0].GetProperty("source").GetString(), jobs[0].GetProperty("bytesDone").GetInt64(),
            jobs[0].GetProperty("bytesTotal").GetInt64()));
        Assert.Equal(JsonValueKind.Null, jobs[2].GetProperty("source").ValueKind);
        var raw = await list.Content.ReadAsStringAsync();
        Assert.DoesNotContain("payload", raw, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("leaseOwner", raw, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("leaseUntil", raw, StringComparison.OrdinalIgnoreCase);

        var jobId = jobs[0].GetProperty("id").GetString();
        var detail = JsonElement.Parse(await (await Send(TestTokens.Admin(), "GET", $"/api/v1/admin/jobs/{jobId}")).Content.ReadAsStringAsync());
        Assert.Equal("fetch:discogs_20261201_releases.xml.gz", detail.GetProperty("job").GetProperty("step").GetString());
        Assert.Contains(detail.GetProperty("log").EnumerateArray(), l => l.GetProperty("message").GetString() == "Downloading discogs_20261201_releases.xml.gz."
                                                                         && l.GetProperty("level").GetString() == "info");

        Assert.Equal(HttpStatusCode.Accepted, (await Send(TestTokens.Admin(), "POST", $"/api/v1/admin/jobs/{jobId}/cancel")).StatusCode);
        var after = JsonElement.Parse(await (await Send(TestTokens.Admin(), "GET", $"/api/v1/admin/jobs/{jobId}")).Content.ReadAsStringAsync());
        Assert.True(after.GetProperty("job").GetProperty("cancelRequested").GetBoolean());
        Assert.Equal("running", after.GetProperty("job").GetProperty("state").GetString()); // only the worker moves a job

        await factory.Database.ScalarAsync<int>("WITH d AS (UPDATE ops.job SET state = 'succeeded' RETURNING 1) SELECT count(*)::int FROM d");
        Assert.Equal(HttpStatusCode.Conflict, (await Send(TestTokens.Admin(), "POST", $"/api/v1/admin/jobs/{jobId}/cancel")).StatusCode);
    }

    [Fact]
    public async Task Unknown_jobs_are_404_and_the_chain_count_is_bounded()
    {
        Assert.Equal(HttpStatusCode.NotFound, (await Send(TestTokens.Admin(), "GET", $"/api/v1/admin/jobs/{Guid.NewGuid()}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Send(TestTokens.Admin(), "POST", $"/api/v1/admin/jobs/{Guid.NewGuid()}/cancel")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(TestTokens.Admin(), "GET", "/api/v1/admin/jobs?chains=0")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(TestTokens.Admin(), "GET", "/api/v1/admin/jobs?chains=21")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Send(TestTokens.Admin(), "GET", "/api/v1/admin/jobs/not-a-guid")).StatusCode);
    }

    [Fact]
    public void A_secret_payload_round_trips_only_under_its_own_purpose()
    {
        var protector = factory.Services.GetRequiredService<IJobPayloadProtector>();

        var ciphertext = protector.Protect("setup.first-admin", "correct horse battery staple");

        Assert.DoesNotContain("horse", System.Text.Encoding.UTF8.GetString(ciphertext), StringComparison.Ordinal);
        Assert.Equal("correct horse battery staple", protector.Unprotect("setup.first-admin", ciphertext));
        Assert.ThrowsAny<System.Security.Cryptography.CryptographicException>(() => protector.Unprotect("other", ciphertext));
    }

    private async Task<HttpResponseMessage> Send(string? token, string method, string path)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), new Uri(path, UriKind.Relative));
        if (token is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await factory.CreateClient().SendAsync(request);
    }
}
