using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Sonstellation.Application.Ops;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Ops;
using Sonstellation.Infrastructure.Admin;
using Sonstellation.Infrastructure.Ops;
using Sonstellation.Infrastructure.Persistence;

namespace Sonstellation.Integration.Tests;

/// <summary>
/// The API on an empty, freshly migrated database (a new installation: nothing imported, so nothing adopted). The socket peer is simulated by a
/// test-only middleware in front of the real pipeline (header <c>X-Test-Peer</c>), so the forwarded-headers rules and rule setup-access-v2 are
/// exercised as in Docker: the web container at 172.30.0.10 is the trusted proxy, the host gateway 172.31.0.1 is a local network.
/// </summary>
public sealed class SetupApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string WebContainer = "172.30.0.10";
    public const string HostGateway = "172.31.0.1";

    public CatalogDatabase Database { get; } = new();

    public async Task InitializeAsync()
    {
        await Database.InitializeAsync();
        await using var scope = Database.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<AdminDbContext>().Database.MigrateAsync();
        await scope.ServiceProvider.GetRequiredService<Sonstellation.Infrastructure.Personal.PersonalDbContext>().Database.MigrateAsync();
        await scope.ServiceProvider.GetRequiredService<OpsDbContext>().Database.MigrateAsync();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("ConnectionStrings:Sonstellation", Database.ConnectionString);
        builder.UseSetting("ForwardedHeaders:KnownNetworks:0", WebContainer + "/32");
        builder.UseSetting("Setup:LocalNetworks:0", HostGateway + "/32");
        builder.UseSetting("Setup:BindAddress", "127.0.0.1");
        builder.UseSetting("Setup:AllowedHosts:0", "api");
        builder.UseSetting("Site:PublicUrl", "https://music.example.org");
        builder.UseSetting("RateLimiting:PermitPerMinutePerIp", "100000");
        builder.ConfigureServices(services => services.AddSingleton<IStartupFilter, TestPeer>());
    }

    async Task IAsyncLifetime.DisposeAsync()
    {
        await base.DisposeAsync();
        await Database.DisposeAsync();
    }

    /// <summary>Test only: the socket peer address, as Kestrel would set it. Without the header the peer stays unknown (null).</summary>
    private sealed class TestPeer : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((ctx, nextMiddleware) =>
            {
                if (ctx.Request.Headers.TryGetValue("X-Test-Peer", out var peer)) ctx.Connection.RemoteIpAddress = IPAddress.Parse(peer.ToString());
                ctx.Request.Headers.Remove("X-Test-Peer");
                return nextMiddleware(ctx);
            });
            next(app);
        };
    }
}

/// <summary>D-52 / rule setup-access-v2 through the real pipeline: who gets an answer, and that it is always a 404 otherwise.</summary>
[Trait("Category", "Docker")]
public sealed class SetupAccessApiTests(SetupApiFactory factory) : IClassFixture<SetupApiFactory>
{
    public static TheoryData<string, string> Endpoints => new()
    {
        { "GET", "/api/v1/setup/progress" },
        { "POST", "/api/v1/setup/probe" },
        { "POST", "/api/v1/setup/start" },
        { "PUT", "/api/v1/setup/wikimedia-contact" },
        { "PUT", "/api/v1/setup/keys/anthropic" },
        { "POST", "/api/v1/setup/admin" },
        { "POST", "/api/v1/setup/finish" },
    };

    [Theory]
    [InlineData("127.0.0.1", null, true)]
    [InlineData("::1", null, true)]
    [InlineData("::ffff:127.0.0.1", null, true)]
    [InlineData(SetupApiFactory.WebContainer, "127.0.0.1", true)]
    [InlineData(SetupApiFactory.WebContainer, SetupApiFactory.HostGateway, true)]
    [InlineData(SetupApiFactory.WebContainer, "192.168.1.20", false)]
    [InlineData(SetupApiFactory.WebContainer, "172.31.0.2", false)]
    [InlineData(SetupApiFactory.WebContainer, null, false)] // the web tier vouched for nobody: its own address is not local
    [InlineData("192.168.1.20", "127.0.0.1", false)] // forwarding headers from an untrusted peer are ignored
    [InlineData("10.0.0.5", null, false)]
    [InlineData(null, null, false)] // unknown peer (fails closed)
    public async Task Only_a_local_client_gets_the_progress_and_everyone_else_a_404(string? peer, string? forwardedFor, bool answered)
    {
        var response = await SendAsync("GET", "/api/v1/setup/progress", peer, forwardedFor);

        Assert.Equal(answered ? HttpStatusCode.OK : HttpStatusCode.NotFound, response.StatusCode);
        if (answered) Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
    }

    [Theory]
    [MemberData(nameof(Endpoints))]
    public async Task Every_setup_operation_is_a_404_for_a_remote_client(string method, string path)
    {
        var response = await SendAsync(method, path, SetupApiFactory.WebContainer, "192.168.1.20", "{}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(0L, await factory.Database.ScalarAsync<long>("SELECT count(*) FROM ops.job"));
    }

    [Theory]
    [InlineData("evil.example")] // DNS rebinding: the page's own name now resolves to 127.0.0.1
    [InlineData("evil.example:8080")]
    [InlineData("localhost.evil.example")]
    [InlineData("api.evil.example")]
    public async Task A_rebound_host_name_gets_a_404_although_the_client_is_loopback(string host)
    {
        foreach (var (method, path) in new[] { ("GET", "/api/v1/setup/progress"), ("GET", "/api/v1/setup/status"), ("POST", "/api/v1/setup/finish") })
        {
            var response = await SendAsync(method, path, "127.0.0.1", null, method == "GET" ? null : "{}", host: host);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }
    }

    [Theory]
    [InlineData("localhost:8080")]
    [InlineData("127.0.0.1:8080")]
    [InlineData("[::1]:8080")]
    [InlineData("api:8080")] // the web container's server-side call (Setup__AllowedHosts)
    [InlineData("music.example.org")] // the public web host (Site__PublicUrl)
    public async Task Loopback_and_configured_host_names_are_answered(string host) =>
        Assert.Equal(HttpStatusCode.OK, (await SendAsync("GET", "/api/v1/setup/progress", "127.0.0.1", null, host: host)).StatusCode);

    [Theory]
    [InlineData("http://evil.example:3000", null)]
    [InlineData("http://evil.example:3000", "same-origin")]
    [InlineData("null", null)]
    [InlineData(null, "cross-site")]
    [InlineData(null, "same-site")]
    [InlineData("http://localhost:3000", "cross-site")]
    public async Task A_cross_site_change_is_refused_and_changes_nothing(string? origin, string? fetchSite)
    {
        foreach (var (method, path, body) in new[]
                 {
                     ("POST", "/api/v1/setup/admin", HostileAdmin),
                     ("PUT", "/api/v1/setup/keys/anthropic", """{"value":"sk-ant-evil-0123456789"}"""),
                     ("PUT", "/api/v1/setup/wikimedia-contact", """{"contact":"evil@example.org"}"""),
                     ("POST", "/api/v1/setup/finish", "{}"),
                     ("POST", "/api/v1/setup/start", """{"sources":["musicbrainz"]}"""),
                     ("POST", "/api/v1/setup/probe", "{}"),
                 })
        {
            var response = await SendAsync(method, path, "127.0.0.1", null, body, origin: origin, fetchSite: fetchSite);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }

        Assert.Equal(0L, await factory.Database.ScalarAsync<long>("SELECT count(*) FROM ops.job"));
        Assert.Equal(0L, await factory.Database.ScalarAsync<long>("SELECT count(*) FROM admin.credential"));
        Assert.Equal("not_started", await factory.Database.ScalarAsync<string>("SELECT phase FROM ops.installation"));
    }

    [Theory]
    [InlineData(null, null)] // the BFF calls server-side and sends neither header
    [InlineData("http://localhost:3000", "same-origin")]
    [InlineData("https://music.example.org", null)]
    [InlineData(null, "none")]
    public async Task A_same_origin_change_is_accepted(string? origin, string? fetchSite)
    {
        var response = await SendAsync("PUT", "/api/v1/setup/wikimedia-contact", "127.0.0.1", null, """{"contact":"https://example.org/contact"}""",
            origin: origin, fetchSite: fetchSite);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    private const string HostileAdmin = """{"email":"evil@example.org","password":"correct horse battery","passwordConfirmation":"correct horse battery"}""";

    [Fact]
    public async Task The_status_answers_a_remote_visitor_with_the_phase_only_and_may_be_cached_briefly()
    {
        var response = await SendAsync("GET", "/api/v1/setup/status", SetupApiFactory.WebContainer, "192.168.1.20");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal((true, TimeSpan.FromSeconds(5)), (response.Headers.CacheControl!.Private, response.Headers.CacheControl.MaxAge));
        var body = JsonElement.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(["phase"], body.EnumerateObject().Select(p => p.Name));
        Assert.Equal("not_started", body.GetProperty("phase").GetString());
    }

    public static TheoryData<string?, string?, string?, string?, bool> Exposures => new()
    {
        // bind address, trusted proxy hops, peer, X-Forwarded-For → answered
        { "0.0.0.0", null, SetupApiFactory.WebContainer, SetupApiFactory.HostGateway, false }, // published on every interface: a LAN client arrives as the gateway
        { "0.0.0.0", null, SetupApiFactory.WebContainer, "127.0.0.1", false },
        { "0.0.0.0", null, "127.0.0.1", null, false },
        { "192.168.1.10", null, SetupApiFactory.WebContainer, SetupApiFactory.HostGateway, false },
        { "", null, SetupApiFactory.WebContainer, SetupApiFactory.HostGateway, false }, // no declared binding: the gateway proves nothing
        { "", null, "127.0.0.1", null, true }, // but a true loopback client is this computer
        { "127.0.0.1", "1", SetupApiFactory.WebContainer, SetupApiFactory.HostGateway, false }, // behind a proxy the gateway shortcut is off
        { "127.0.0.1", "1", SetupApiFactory.WebContainer, "127.0.0.1", true },
        { "127.0.0.1", "0", SetupApiFactory.WebContainer, SetupApiFactory.HostGateway, true },
    };

    [Theory]
    [MemberData(nameof(Exposures))]
    public async Task The_published_address_and_proxies_decide_whether_the_gateway_counts(string? bind, string? hops, string? peer, string? forwardedFor, bool answered)
    {
        using var exposed = factory.WithWebHostBuilder(b =>
        {
            b.UseSetting("Setup:BindAddress", bind);
            if (hops is not null) b.UseSetting("Setup:TrustedProxyHops", hops);
        });
        using var client = exposed.CreateClient();
        foreach (var (method, path) in new[] { ("GET", "/api/v1/setup/progress"), ("POST", "/api/v1/setup/probe"), ("POST", "/api/v1/setup/finish") })
        {
            using var request = new HttpRequestMessage(new HttpMethod(method), new Uri(path, UriKind.Relative));
            if (peer is not null) request.Headers.Add("X-Test-Peer", peer);
            if (forwardedFor is not null) request.Headers.Add("X-Forwarded-For", forwardedFor);
            if (method != "GET") request.Content = new StringContent("{}", Encoding.UTF8, "application/json");
            var response = await client.SendAsync(request);
            // Answered: anything but the 404 of a closed door (finish answers 409 while steps are missing; the probe 202).
            Assert.Equal(answered, response.StatusCode != HttpStatusCode.NotFound);
        }

        // The phase stays public either way, so the web tier can say why setup does not open.
        using var status = new HttpRequestMessage(HttpMethod.Get, new Uri("/api/v1/setup/status", UriKind.Relative));
        status.Headers.Add("X-Test-Peer", SetupApiFactory.WebContainer);
        status.Headers.Add("X-Forwarded-For", "192.168.1.20");
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(status)).StatusCode);
    }

    [Theory]
    [InlineData("Setup:TrustedProxyHops", "-1")]
    [InlineData("Setup:TrustedProxyHops", "many")]
    [InlineData("Setup:LocalNetworks:0", "172.31.0.1")]
    public void A_malformed_setup_setting_stops_the_api_at_start(string key, string value)
    {
        using var broken = factory.WithWebHostBuilder(b => b.UseSetting(key, value));

        Assert.ThrowsAny<Exception>(() => broken.CreateClient());
    }

    private async Task<HttpResponseMessage> SendAsync(
        string method, string path, string? peer, string? forwardedFor, string? json = null, string? host = null, string? origin = null, string? fetchSite = null)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), new Uri(path, UriKind.Relative));
        if (peer is not null) request.Headers.Add("X-Test-Peer", peer);
        if (host is not null) request.Headers.Host = host;
        if (origin is not null) request.Headers.Add("Origin", origin);
        if (fetchSite is not null) request.Headers.Add("Sec-Fetch-Site", fetchSite);
        if (forwardedFor is not null) request.Headers.Add("X-Forwarded-For", forwardedFor);
        if (json is not null) request.Content = new StringContent(json, Encoding.UTF8, "application/json");
        return await factory.CreateClient().SendAsync(request);
    }
}

/// <summary>D-49 / D-51: the whole setup through the API on a fresh installation, ending with every setup endpoint gone.</summary>
[Trait("Category", "Docker")]
public sealed class SetupFlowApiTests(SetupApiFactory factory) : IClassFixture<SetupApiFactory>
{
    private IJobQueue Queue => factory.Database.Services.GetRequiredService<IJobQueue>();

    [Fact]
    public async Task A_fresh_installation_is_set_up_and_then_setup_is_gone_for_everyone()
    {
        // Disk check: a probe job, reused while it runs.
        var probe = await SendAsync("POST", "/api/v1/setup/probe");
        Assert.Equal(HttpStatusCode.Accepted, probe.StatusCode);
        var probeId = JsonElement.Parse(await probe.Content.ReadAsStringAsync()).GetProperty("jobId").GetGuid();
        Assert.Equal(probeId, JsonElement.Parse(await (await SendAsync("POST", "/api/v1/setup/probe")).Content.ReadAsStringAsync()).GetProperty("jobId").GetGuid());

        // Sources: MusicBrainz is required; Wikimedia needs its contact first; unknown or repeated names are refused.
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync("POST", "/api/v1/setup/start", """{"sources":["discogs"]}""")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync("POST", "/api/v1/setup/start", """{"sources":["musicbrainz","musicbrainz"]}""")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync("POST", "/api/v1/setup/start", """{"sources":["MusicBrainz"]}""")).StatusCode);
        var noContact = await SendAsync("POST", "/api/v1/setup/start", """{"sources":["musicbrainz","wikimedia"]}""");
        Assert.Contains("wikimedia_contact_missing", await noContact.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync("PUT", "/api/v1/setup/wikimedia-contact", """{"contact":"http://example.org"}""")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync("PUT", "/api/v1/setup/wikimedia-contact", """{"contact":"robert@example.org"}""")).StatusCode);
        var started = await SendAsync("POST", "/api/v1/setup/start", """{"sources":["musicbrainz","wikimedia","discogs"]}""");
        Assert.Equal(HttpStatusCode.Accepted, started.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await SendAsync("POST", "/api/v1/setup/start", """{"sources":["musicbrainz"]}""")).StatusCode);
        Assert.Equal("in_progress", await factory.Database.ScalarAsync<string>("SELECT phase FROM ops.installation"));

        // The key, write-only, audited as setup without its value.
        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync("PUT", "/api/v1/setup/keys/anthropic", """{"value":"sk-ant-setup-test-0123456789"}""")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await SendAsync("PUT", "/api/v1/setup/keys/anthropic", JsonSerializer.Serialize(new { value = new string('x', 5000) }))).StatusCode);

        // The first administrator: field errors by code; then queued, encrypted, and refused while it runs.
        var invalid = await SendAsync("POST", "/api/v1/setup/admin", """{"email":"nope","password":"short","passwordConfirmation":"other"}""");
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        var errors = JsonElement.Parse(await invalid.Content.ReadAsStringAsync()).GetProperty("errors");
        Assert.Equal("invalid", errors.GetProperty("email")[0].GetString());
        Assert.Equal("too_short", errors.GetProperty("password")[0].GetString());
        const string Admin = """{"email":"Robert@Example.org","password":"correct horse battery","passwordConfirmation":"correct horse battery"}""";
        Assert.Equal(HttpStatusCode.Accepted, (await SendAsync("POST", "/api/v1/setup/admin", Admin)).StatusCode);
        var busy = await SendAsync("POST", "/api/v1/setup/admin", Admin);
        Assert.Equal(HttpStatusCode.Conflict, busy.StatusCode);
        Assert.Contains("admin_busy", await busy.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(0L, await factory.Database.ScalarAsync<long>(
            "SELECT count(*) FROM ops.job WHERE kind = 'first-admin' AND (payload::text LIKE '%horse%' OR payload::text LIKE '%robert%' OR position('horse'::bytea in encrypted_payload) > 0)"));
        Assert.Equal(1L, await factory.Database.ScalarAsync<long>("SELECT count(*) FROM ops.job WHERE kind = 'first-admin' AND encrypted_payload IS NOT NULL"));

        // Progress: everything the screen needs, never the e-mail address or the key.
        var progressText = await (await SendAsync("GET", "/api/v1/setup/progress")).Content.ReadAsStringAsync();
        var progress = JsonElement.Parse(progressText);
        Assert.Equal("in_progress", progress.GetProperty("phase").GetString());
        Assert.Equal(["download", "import", "download", "import", "download", "import", "maintenance"],
            progress.GetProperty("chain").EnumerateArray().Select(j => j.GetProperty("kind").GetString()));
        Assert.Equal("first-admin", progress.GetProperty("adminJob").GetProperty("kind").GetString());
        Assert.Equal("probe", progress.GetProperty("probeJob").GetProperty("kind").GetString());
        Assert.True(progress.GetProperty("wikimediaContactSet").GetBoolean());
        Assert.True(progress.GetProperty("anthropicKeySet").GetBoolean());
        Assert.Equal(["catalogue", "data_jobs_running", "admin"], progress.GetProperty("missing").EnumerateArray().Select(m => m.GetString()));
        Assert.DoesNotContain("robert", progressText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("sk-ant", progressText, StringComparison.Ordinal);

        // Finish refuses while anything is missing.
        var early = await SendAsync("POST", "/api/v1/setup/finish");
        Assert.Equal(HttpStatusCode.Conflict, early.StatusCode);
        Assert.Contains("data_jobs_running", await early.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        // The worker's part, done by hand: the jobs succeed (the first admin's payload is wiped as the job ends) and the catalogue is imported.
        await using (var admin = await Queue.ClaimInLaneAsync("w", TimeSpan.FromMinutes(1), JobLane.Control, CancellationToken.None))
        {
            Assert.Equal(JobKind.Probe, admin!.Job.Kind);
            await admin.CompleteAsync(JobOutcome.Succeeded, CancellationToken.None);
        }

        await using (var admin = await Queue.ClaimInLaneAsync("w", TimeSpan.FromMinutes(1), JobLane.Control, CancellationToken.None))
        {
            Assert.Equal(JobKind.FirstAdmin, admin!.Job.Kind);
            await admin.CompleteAsync(JobOutcome.Succeeded, CancellationToken.None);
        }

        Assert.Equal(0L, await factory.Database.ScalarAsync<long>("SELECT count(*) FROM ops.job WHERE encrypted_payload IS NOT NULL"));
        await factory.Database.ScalarAsync<int>("WITH u AS (UPDATE ops.job SET state = 'succeeded', finished_at = now() WHERE state = 'queued' RETURNING 1) SELECT count(*)::int FROM u");
        await factory.Database.ScalarAsync<int>("""
            WITH i AS (INSERT INTO ingest.import_run (id, source, source_version, pipeline_version, state, requested_at)
                       VALUES (gen_random_uuid(), 'MusicBrainz', 'v', 'p', 'Completed', now()) RETURNING 1)
            SELECT count(*)::int FROM i
            """);
        var adminCreatedAgain = await SendAsync("POST", "/api/v1/setup/admin", Admin.Replace("Robert", "other", StringComparison.Ordinal));
        Assert.Contains("admin_exists", await adminCreatedAgain.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync("POST", "/api/v1/setup/finish")).StatusCode);
        Assert.Equal("completed", await factory.Database.ScalarAsync<string>("SELECT phase FROM ops.installation"));
        Assert.Equal(1L, await factory.Database.ScalarAsync<long>(
            "SELECT count(*) FROM admin.audit WHERE actor_subject = 'setup' AND target = 'wikimediaContact'"));

        // Completed: nothing answers any more, not even the status, not even to loopback.
        foreach (var (method, path) in new[] { ("GET", "/api/v1/setup/status"), ("GET", "/api/v1/setup/progress"), ("POST", "/api/v1/setup/finish"),
                     ("POST", "/api/v1/setup/admin"), ("POST", "/api/v1/setup/probe") })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(method, path, method == "GET" ? null : "{}")).StatusCode);
        }
    }

    private async Task<HttpResponseMessage> SendAsync(string method, string path, string? json = null)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), new Uri(path, UriKind.Relative));
        request.Headers.Add("X-Test-Peer", "127.0.0.1");
        if (json is not null) request.Content = new StringContent(json, Encoding.UTF8, "application/json");
        return await factory.CreateClient().SendAsync(request);
    }
}

/// <summary>An installation filled before setup existed (the shared API fixture imports the catalogue, then migrates ops): adopted, so no setup at all.</summary>
[Trait("Category", "Docker")]
public sealed class SetupAdoptedApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Fact]
    public async Task An_adopted_installation_has_no_setup_even_for_loopback()
    {
        var response = await factory.CreateClient().GetAsync(new Uri("/api/v1/setup/status", UriKind.Relative));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.True(await factory.Database.ScalarAsync<bool>("SELECT adopted FROM ops.installation"));
    }
}
