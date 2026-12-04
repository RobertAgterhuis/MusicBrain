using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace Sonstellation.Infrastructure.Ingest.Wikimedia;

/// <summary>Fetch settings. The User-Agent must name the project and a contact URL (Wikimedia policy, ADR 0008); it is never defaulted.</summary>
public sealed record WikimediaFetchOptions(string UserAgent, IReadOnlyList<string> Languages, TimeSpan WikidataInterval, TimeSpan WikipediaInterval)
{
    public static WikimediaFetchOptions Create(string? userAgent, TimeSpan? wikidataInterval = null, TimeSpan? wikipediaInterval = null)
    {
        if (string.IsNullOrWhiteSpace(userAgent) || !userAgent.Contains('(', StringComparison.Ordinal) || !userAgent.Contains("http", StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                "Set Wikimedia__UserAgent, e.g. \"Sonstellation/0.1 (https://<project-url>)\": Wikimedia requires a contact URL (ADR 0008).");
        }

        return new WikimediaFetchOptions(userAgent, ["en", "nl"], wikidataInterval ?? TimeSpan.FromSeconds(1), wikipediaInterval ?? TimeSpan.FromMilliseconds(100));
    }
}

/// <summary>
/// ADR 0014: the network half of the Wikimedia source. Writes a <see cref="WikimediaSnapshot"/>; it never touches the catalog. Read-only
/// requests only, one at a time with a pause between them; a 429 or a transient 502/503/504 is retried once after its Retry-After or 30 s (the requests are idempotent).
/// </summary>
public sealed partial class WikimediaFetcher(HttpClient http, WikimediaFetchOptions options, TimeProvider time, ILogger<WikimediaFetcher> logger)
{
    internal const string InfluenceQuery = """
        SELECT ?s ?o ?ref WHERE {
          ?s wdt:P434 [] ; p:P737 ?st .
          ?st ps:P737 ?o .
          ?o wdt:P434 [] .
          BIND(EXISTS { ?st prov:wasDerivedFrom [] } AS ?ref)
        }
        """;

    private const int EntityBatch = 50;
    private static readonly Uri Sparql = new("https://query.wikidata.org/sparql");

    /// <summary>Fetches influences between all artists with an MBID on Wikidata, and the lead sections of <paramref name="qids"/>.</summary>
    public async Task<string> FetchAsync(IReadOnlyList<string> qids, string outputDirectory, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(qids);
        var influences = await FetchInfluencesAsync(cancellationToken).ConfigureAwait(false);
        LogStep(logger, "influences", influences.Count);
        var titles = await FetchSitelinksAsync(qids, cancellationToken).ConfigureAwait(false);
        LogStep(logger, "sitelinks", titles.Count);
        var summaries = new List<WikipediaSummary>();
        foreach (var (qid, lang, title) in titles)
        {
            if (await FetchSummaryAsync(qid, lang, title, cancellationToken).ConfigureAwait(false) is { } summary) summaries.Add(summary);
        }

        LogStep(logger, "summaries", summaries.Count);
        return await WikimediaSnapshot.WriteAsync(outputDirectory, influences, summaries, cancellationToken).ConfigureAwait(false);
    }

    internal async Task<IReadOnlyList<WikidataInfluence>> FetchInfluencesAsync(CancellationToken cancellationToken)
    {
        // A new content per attempt: the request (and its content) is disposed after each send.
        using var doc = await SendAsync(() => new HttpRequestMessage(HttpMethod.Post, Sparql) { Content = new FormUrlEncodedContent([new("query", InfluenceQuery)]) },
            "application/sparql-results+json", options.WikidataInterval, cancellationToken).ConfigureAwait(false);
        var byPair = new Dictionary<(string, string), bool>();
        foreach (var b in doc!.RootElement.GetProperty("results").GetProperty("bindings").EnumerateArray())
        {
            var s = Qid(b.GetProperty("s").GetProperty("value").GetString());
            var o = Qid(b.GetProperty("o").GetProperty("value").GetString());
            if (s is null || o is null) continue; // e.g. "unknown value" statements
            var referenced = b.TryGetProperty("ref", out var r) && r.GetProperty("value").GetString() == "true";
            byPair[(s, o)] = byPair.GetValueOrDefault((s, o)) || referenced;
        }

        return [.. byPair.Select(p => new WikidataInfluence(p.Key.Item1, p.Key.Item2, p.Value))];
    }

    internal async Task<IReadOnlyList<(string Qid, string Language, string Title)>> FetchSitelinksAsync(IReadOnlyList<string> qids, CancellationToken cancellationToken)
    {
        var result = new List<(string, string, string)>();
        var sites = string.Join('|', options.Languages.Select(l => l + "wiki"));
        foreach (var batch in qids.Where(WikimediaSnapshot.IsQid).Distinct(StringComparer.Ordinal).Chunk(EntityBatch))
        {
            var uri = new Uri($"https://www.wikidata.org/w/api.php?action=wbgetentities&format=json&props=sitelinks&sitefilter={sites}&ids={string.Join('|', batch)}");
            using var doc = await SendAsync(() => new HttpRequestMessage(HttpMethod.Get, uri), "application/json", options.WikidataInterval, cancellationToken)
                .ConfigureAwait(false);
            if (!doc!.RootElement.TryGetProperty("entities", out var entities)) continue;
            foreach (var qid in batch)
            {
                if (!entities.TryGetProperty(qid, out var e) || !e.TryGetProperty("sitelinks", out var links)) continue;
                foreach (var lang in options.Languages)
                {
                    if (links.TryGetProperty(lang + "wiki", out var link)) result.Add((qid, lang, link.GetProperty("title").GetString()!));
                }
            }
        }

        return result;
    }

    internal async Task<WikipediaSummary?> FetchSummaryAsync(string qid, string lang, string title, CancellationToken cancellationToken)
    {
        var uri = new Uri($"https://{lang}.wikipedia.org/api/rest_v1/page/summary/{Uri.EscapeDataString(title.Replace(' ', '_'))}?redirect=true");
        using var doc = await SendAsync(() => new HttpRequestMessage(HttpMethod.Get, uri), "application/json", options.WikipediaInterval, cancellationToken)
            .ConfigureAwait(false);
        if (doc is null) return null; // 404: the page was moved or deleted after the sitelink was read
        var root = doc.RootElement;
        if (root.TryGetProperty("type", out var type) && type.GetString() != "standard") return null; // disambiguation pages are no bio
        var extract = root.TryGetProperty("extract", out var x) ? x.GetString() : null;
        var revision = root.TryGetProperty("revision", out var rev) ? rev.GetString() : null;
        var page = root.TryGetProperty("content_urls", out var urls) ? urls.GetProperty("desktop").GetProperty("page").GetString() : null;
        if (string.IsNullOrWhiteSpace(extract) || string.IsNullOrWhiteSpace(revision) || page is null) return null;
        return new WikipediaSummary(qid, lang, root.GetProperty("title").GetString() ?? title, revision, extract.Trim(), page, time.GetUtcNow());
    }

    private async Task<JsonDocument?> SendAsync(Func<HttpRequestMessage> create, string accept, TimeSpan pause, CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            using var request = create();
            request.Headers.UserAgent.ParseAdd(options.UserAgent);
            request.Headers.Accept.ParseAdd(accept);
            using var response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
            await Task.Delay(pause, time, cancellationToken).ConfigureAwait(false);
            // Read-only, idempotent requests: one retry is safe for 429 and for transient gateway errors (WDQS answers 502 at times).
            if (attempt == 1 && response.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.BadGateway
                    or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout)
            {
                await Task.Delay(response.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(30), time, cancellationToken).ConfigureAwait(false);
                continue;
            }

            if (response.StatusCode == HttpStatusCode.NotFound) return null;
            response.EnsureSuccessStatusCode();
            var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            await using (stream.ConfigureAwait(false))
            {
                return await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private static string? Qid(string? entityUri)
    {
        var id = entityUri?[(entityUri.LastIndexOf('/') + 1)..];
        return id is not null && WikimediaSnapshot.IsQid(id) ? id : null;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Wikimedia fetch: {Step} = {Count}")]
    private static partial void LogStep(ILogger logger, string step, int count);
}
