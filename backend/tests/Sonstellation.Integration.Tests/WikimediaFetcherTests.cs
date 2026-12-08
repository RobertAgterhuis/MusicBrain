using System.Net;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Sonstellation.Application.Ports;
using Sonstellation.Infrastructure.Ingest.Wikimedia;

namespace Sonstellation.Integration.Tests;

/// <summary>The fetcher against canned Wikimedia responses: parsing, policy (User-Agent, 429), and a byte-stable snapshot.</summary>
public sealed class WikimediaFetcherTests : IDisposable
{
    private readonly CannedHandler _handler = new();
    private readonly HttpClient _http;
    private readonly WikimediaFetcher _fetcher;

    public WikimediaFetcherTests()
    {
        _http = new HttpClient(_handler);
        var options = WikimediaFetchOptions.Create("Sonstellation-test/0.1 (https://example.org/contact)", TimeSpan.Zero, TimeSpan.Zero);
        _fetcher = new WikimediaFetcher(_http, options, new FakeTimeProvider(new DateTimeOffset(2026, 12, 4, 0, 0, 0, TimeSpan.Zero)),
            NullLogger<WikimediaFetcher>.Instance);
    }

    public void Dispose()
    {
        _http.Dispose();
        _handler.Dispose();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Sonstellation/0.1")]
    public void A_user_agent_without_a_contact_url_is_refused(string? userAgent) =>
        Assert.Throws<InvalidOperationException>(() => WikimediaFetchOptions.Create(userAgent));

    [Fact]
    public async Task Influences_are_parsed_deduplicated_and_referenced_wins()
    {
        _handler.Respond("query.wikidata.org", """
            {"results":{"bindings":[
              {"s":{"value":"http://www.wikidata.org/entity/Q162586"},"o":{"value":"http://www.wikidata.org/entity/Q175514"},"ref":{"value":"false"}},
              {"s":{"value":"http://www.wikidata.org/entity/Q162586"},"o":{"value":"http://www.wikidata.org/entity/Q175514"},"ref":{"value":"true"}},
              {"s":{"value":"http://www.wikidata.org/entity/Q1"},"o":{"value":"http://www.wikidata.org/.well-known/genid/abc"},"ref":{"value":"true"}}
            ]}}
            """);

        var influences = await _fetcher.FetchInfluencesAsync(CancellationToken.None);

        Assert.Equal([new WikidataInfluence("Q162586", "Q175514", true)], influences);
        Assert.All(_handler.Requests, r => Assert.Contains("https://example.org/contact", r.UserAgent, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.BadGateway)]
    [InlineData(HttpStatusCode.GatewayTimeout)]
    public async Task A_429_or_transient_gateway_error_is_retried_once(HttpStatusCode status)
    {
        _handler.RespondOnce("query.wikidata.org", status);
        _handler.Respond("query.wikidata.org", """{"results":{"bindings":[]}}""");

        Assert.Empty(await _fetcher.FetchInfluencesAsync(CancellationToken.None));
        Assert.Equal(2, _handler.Requests.Count);
    }

    [Fact]
    public async Task A_second_gateway_error_fails_the_fetch()
    {
        _handler.RespondOnce("query.wikidata.org", HttpStatusCode.BadGateway);
        _handler.Respond("query.wikidata.org", HttpStatusCode.BadGateway);

        await Assert.ThrowsAsync<HttpRequestException>(() => _fetcher.FetchInfluencesAsync(CancellationToken.None));
        Assert.Equal(2, _handler.Requests.Count);
    }

    [Fact]
    public async Task Disambiguation_pages_and_missing_pages_give_no_bio()
    {
        _handler.Respond("en.wikipedia.org/api/rest_v1/page/summary/Nirvana", """{"type":"disambiguation","title":"Nirvana","extract":"Nirvana may refer to"}""");
        _handler.Respond("nl.wikipedia.org", HttpStatusCode.NotFound);

        Assert.Null(await _fetcher.FetchSummaryAsync("Q11649", "en", "Nirvana", CancellationToken.None));
        Assert.Null(await _fetcher.FetchSummaryAsync("Q11649", "nl", "Nirvana (band)", CancellationToken.None));
    }

    [Fact]
    public async Task A_full_fetch_writes_a_snapshot_the_pipeline_can_read_and_the_same_answers_give_the_same_version()
    {
        _handler.Respond("query.wikidata.org", """{"results":{"bindings":[{"s":{"value":"http://www.wikidata.org/entity/Q162586"},"o":{"value":"http://www.wikidata.org/entity/Q175514"},"ref":{"value":"true"}}]}}""");
        _handler.Respond("www.wikidata.org/w/api.php", """{"entities":{"Q175514":{"sitelinks":{"enwiki":{"title":"King's X"}}}}}""");
        _handler.Respond("en.wikipedia.org", """
            {"type":"standard","title":"King's X","extract":"King's X is an American rock band.","revision":"123456",
             "content_urls":{"desktop":{"page":"https://en.wikipedia.org/wiki/King%27s_X"}}}
            """);
        var dir1 = Directory.CreateTempSubdirectory("wm-");
        var dir2 = Directory.CreateTempSubdirectory("wm-");
        try
        {
            var v1 = await _fetcher.FetchAsync(["Q175514"], dir1.FullName, CancellationToken.None);
            var v2 = await _fetcher.FetchAsync(["Q175514"], dir2.FullName, CancellationToken.None);
            var snapshot = await WikimediaSnapshot.ReadAsync(dir1.FullName, CancellationToken.None);

            Assert.Equal(v1, v2);
            Assert.Equal(v1, snapshot.Version);
            Assert.Equal("King's X is an American rock band.", Assert.Single(snapshot.Summaries).Extract);
            Assert.Contains("sitefilter=enwiki|nlwiki", _handler.Requests.First(r => r.Uri.Contains("wbgetentities", StringComparison.Ordinal)).Uri,
                StringComparison.Ordinal);
        }
        finally
        {
            dir1.Delete(true);
            dir2.Delete(true);
        }
    }

    [Theory]
    [InlineData("https://query.wikidata.org/sparql", true)]
    [InlineData("https://www.wikidata.org/w/api.php", true)]
    [InlineData("https://wikidata.org/w/api.php", true)]
    [InlineData("https://en.wikipedia.org/api/rest_v1/page/summary/X", true)]
    [InlineData("https://zh-min-nan.wikipedia.org/api/rest_v1/page/summary/X", true)]
    [InlineData("https://EN.WIKIPEDIA.ORG/x", true)]
    [InlineData("http://en.wikipedia.org/x", false)] // https only
    [InlineData("https://en.wikipedia.org:8443/x", false)] // default port only
    [InlineData("https://user@en.wikipedia.org/x", false)]
    [InlineData("https://e.wikipedia.org/x", false)] // a language is 2 to 12 letters
    [InlineData("https://abcdefghijklm.wikipedia.org/x", false)]
    [InlineData("https://en.m.wikipedia.org/x", false)]
    [InlineData("https://en.wikipedia.org.evil.example/x", false)]
    [InlineData("https://evil.example/x", false)]
    [InlineData("https://commons.wikimedia.org/x", false)]
    public void Only_wikidata_and_language_wikipedia_hosts_are_allowed(string uri, bool allowed) =>
        Assert.Equal(allowed, WikimediaHosts.IsAllowed(new Uri(uri)));

    [Fact]
    public async Task A_redirect_off_the_wikimedia_hosts_is_refused_and_one_on_them_is_followed()
    {
        _handler.Redirect("summary/Moved", "https://en.wikipedia.org/api/rest_v1/page/summary/Target");
        _handler.Respond("summary/Target", Summary("Target"));
        _handler.Redirect("summary/Evil", "https://evil.example/steal");

        var followed = await _fetcher.FetchSummaryAsync("Q1", "en", "Moved", CancellationToken.None);
        var refused = await Assert.ThrowsAsync<Sonstellation.Application.Ports.JobFailedException>(
            () => _fetcher.FetchSummaryAsync("Q2", "en", "Evil", CancellationToken.None));

        Assert.Equal("Target", followed!.Title);
        Assert.Equal(Sonstellation.Domain.Ops.JobErrorCodes.HostNotAllowed, refused.ErrorCode);
        Assert.DoesNotContain(_handler.Requests, r => r.Uri.Contains("evil.example", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_response_over_the_size_cap_is_refused()
    {
        _handler.Respond("summary/Huge", "\"" + new string('x', (int)WikimediaFetcher.MaxResponseBytes) + "\"");

        var refused = await Assert.ThrowsAsync<Sonstellation.Application.Ports.JobFailedException>(
            () => _fetcher.FetchSummaryAsync("Q3", "en", "Huge", CancellationToken.None));

        Assert.Equal(Sonstellation.Domain.Ops.JobErrorCodes.FileTooLarge, refused.ErrorCode);
    }

    [Fact]
    public async Task A_fetch_reports_each_phase_with_its_counter_and_its_count_without_asking_wikimedia_anything_more()
    {
        // The owner's install: 32 minutes on step "fetch" with nothing moving. 120 artists = 3 batches of 50 site links; 2 pages each for the
        // first 3 artists; one of the 6 pages is gone (404).
        var qids = Enumerable.Range(1, 120).Select(i => $"Q{i}").ToList();
        _handler.Respond("query.wikidata.org", """{"results":{"bindings":[{"s":{"value":"http://www.wikidata.org/entity/Q1"},"o":{"value":"http://www.wikidata.org/entity/Q2"}},{"s":{"value":"http://www.wikidata.org/entity/Q2"},"o":{"value":"http://www.wikidata.org/entity/Q3"}}]}}""");
        _handler.Respond("ids=Q1|", """{"entities":{"Q1":{"sitelinks":{"enwiki":{"title":"One"},"nlwiki":{"title":"Een"}}},"Q2":{"sitelinks":{"enwiki":{"title":"Two"},"nlwiki":{"title":"Twee"}}},"Q3":{"sitelinks":{"enwiki":{"title":"Three"},"nlwiki":{"title":"Gone"}}}}}""");
        _handler.Respond("www.wikidata.org/w/api.php", """{"entities":{}}""");
        foreach (var title in new[] { "One", "Een", "Two", "Twee", "Three" }) _handler.Respond($"/page/summary/{title}?", Summary(title));
        var reports = new List<WikimediaFetchReport>();
        var dir = Directory.CreateTempSubdirectory("wm-");
        try
        {
            await _fetcher.FetchAsync(qids, dir.FullName, CancellationToken.None, (report, _) =>
            {
                reports.Add(report);
                return Task.CompletedTask;
            });
        }
        finally
        {
            dir.Delete(true);
        }

        Assert.Equal(
        [
            new(WikimediaFetchPhase.Influences, 0, null, null),
            new(WikimediaFetchPhase.Influences, 0, null, 2),
            new(WikimediaFetchPhase.SiteLinks, 0, 120, null),
            new(WikimediaFetchPhase.SiteLinks, 50, 120, null),
            new(WikimediaFetchPhase.SiteLinks, 100, 120, null),
            new(WikimediaFetchPhase.SiteLinks, 120, 120, null),
            new(WikimediaFetchPhase.SiteLinks, 120, 120, 6),
            new(WikimediaFetchPhase.Texts, 0, 6, null),
            new(WikimediaFetchPhase.Texts, 1, 6, null),
            new(WikimediaFetchPhase.Texts, 2, 6, null),
            new(WikimediaFetchPhase.Texts, 3, 6, null),
            new(WikimediaFetchPhase.Texts, 4, 6, null),
            new(WikimediaFetchPhase.Texts, 5, 6, null),
            new(WikimediaFetchPhase.Texts, 6, 6, null),
            new(WikimediaFetchPhase.Texts, 6, 6, 5),
        ], reports);
        // Politeness unchanged: one influence query, one site-link request per 50 artists, one request per page — and the same User-Agent on each.
        Assert.Equal(1 + 3 + 6, _handler.Requests.Count);
        Assert.All(_handler.Requests, r => Assert.Equal("Sonstellation-test/0.1 (https://example.org/contact)", r.UserAgent));
    }

    [Fact]
    public async Task The_job_shows_each_phase_as_a_step_with_a_counter_and_logs_what_the_phase_found()
    {
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 8, 9, 0, 0, TimeSpan.Zero));
        var lease = new ProgressLease();
        var progress = new Sonstellation.Infrastructure.Ingest.Jobs.WikimediaJobProgress(lease, artists: 10_000, time);

        await progress.ReportAsync(new(WikimediaFetchPhase.Influences, 0, null, null), default);
        await progress.ReportAsync(new(WikimediaFetchPhase.Influences, 0, null, 8965), default);
        await progress.ReportAsync(new(WikimediaFetchPhase.SiteLinks, 0, 10_000, null), default);
        await progress.ReportAsync(new(WikimediaFetchPhase.SiteLinks, 50, 10_000, null), default); // within two seconds of the last: not written
        time.Advance(TimeSpan.FromSeconds(2));
        await progress.ReportAsync(new(WikimediaFetchPhase.SiteLinks, 100, 10_000, null), default);
        await progress.ReportAsync(new(WikimediaFetchPhase.SiteLinks, 10_000, 10_000, null), default); // the last one always
        await progress.ReportAsync(new(WikimediaFetchPhase.SiteLinks, 10_000, 10_000, 15_016), default);
        await progress.ReportAsync(new(WikimediaFetchPhase.Texts, 0, 15_016, null), default);
        for (var page = 1; page <= 30; page++)
        {
            time.Advance(TimeSpan.FromMilliseconds(200)); // a page every 200 ms: one write per two seconds, not one per page
            await progress.ReportAsync(new(WikimediaFetchPhase.Texts, page, 15_016, null), default);
        }

        await progress.ReportAsync(new(WikimediaFetchPhase.Texts, 15_016, 15_016, null), default);
        await progress.ReportAsync(new(WikimediaFetchPhase.Texts, 15_016, 15_016, 14_482), default);

        Assert.Equal(
        [
            new JobProgress("wikimedia:influences", 0, null, 10_000),
            new JobProgress("wikimedia:sitelinks", 0, 10_000, 10_000),
            new JobProgress("wikimedia:sitelinks", 100, 10_000, 10_000),
            new JobProgress("wikimedia:sitelinks", 10_000, 10_000, 10_000),
            new JobProgress("wikimedia:texts", 0, 15_016, 10_000),
            new JobProgress("wikimedia:texts", 10, 15_016, 10_000),
            new JobProgress("wikimedia:texts", 20, 15_016, 10_000),
            new JobProgress("wikimedia:texts", 30, 15_016, 10_000),
            new JobProgress("wikimedia:texts", 15_016, 15_016, 10_000),
        ], lease.Reports);
        Assert.Equal(
        [
            "Wikidata: 8965 influences between artists.",
            "Wikidata: 15016 Wikipedia pages for 10000 artists.",
            "Wikipedia: 14482 texts from 15016 pages.",
        ], lease.Logs);
    }

    private sealed class ProgressLease : IJobLease
    {
        public List<JobProgress> Reports { get; } = [];

        public List<string> Logs { get; } = [];

        public JobRecord Job => throw new NotSupportedException();

        public Task ReportAsync(JobProgress progress, CancellationToken cancellationToken)
        {
            Reports.Add(progress);
            return Task.CompletedTask;
        }

        public Task LogAsync(JobLogLevel level, string message, CancellationToken cancellationToken)
        {
            Assert.Equal(JobLogLevel.Info, level);
            Logs.Add(message);
            return Task.CompletedTask;
        }

        public Task<LeaseStatus> HeartbeatAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task StepDoneAsync(string stepName, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task SetResultAsync(string result, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<byte[]?> ReadEncryptedPayloadAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task CompleteAsync(JobOutcome outcome, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task ReleaseAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private static string Summary(string title) =>
        """{"type":"standard","title":"TITLE","extract":"A band.","revision":"1","content_urls":{"desktop":{"page":"https://en.wikipedia.org/wiki/TITLE"}}}"""
            .Replace("TITLE", title, StringComparison.Ordinal);

    private sealed class CannedHandler : HttpMessageHandler
    {
        private readonly List<(string Match, HttpStatusCode Status, string Body, bool Once)> _answers = [];
        private readonly List<(string Match, string Location)> _redirects = [];

        public List<(string Uri, string UserAgent)> Requests { get; } = [];

        public void Redirect(string match, string location) => _redirects.Add((match, location));

        public void Respond(string match, string json) => _answers.Add((match, HttpStatusCode.OK, json, false));

        public void Respond(string match, HttpStatusCode status) => _answers.Add((match, status, "", false));

        public void RespondOnce(string match, HttpStatusCode status) => _answers.Add((match, status, "", true));

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = Uri.UnescapeDataString(request.RequestUri!.ToString());
            Requests.Add((uri, request.Headers.UserAgent.ToString()));
            if (_redirects.FirstOrDefault(r => uri.Contains(r.Match, StringComparison.Ordinal)) is { Location: { } location })
            {
                var redirect = new HttpResponseMessage(HttpStatusCode.Found);
                redirect.Headers.Location = new Uri(location);
                return Task.FromResult(redirect);
            }

            var i = _answers.FindIndex(a => uri.Contains(a.Match, StringComparison.Ordinal));
            if (i < 0) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            var answer = _answers[i];
            if (answer.Once) _answers.RemoveAt(i);
            var response = new HttpResponseMessage(answer.Status) { Content = new StringContent(answer.Body, Encoding.UTF8, "application/json") };
            if ((int)answer.Status is 429 or 502 or 503 or 504) response.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.Zero);
            return Task.FromResult(response);
        }
    }
}
