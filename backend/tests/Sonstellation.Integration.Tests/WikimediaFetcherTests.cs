using System.Net;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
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
