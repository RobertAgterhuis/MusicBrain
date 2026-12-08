using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Ops;

namespace Sonstellation.Infrastructure.Ingest.Wikimedia;

/// <summary>
/// The hosts the Wikimedia fetch may reach (ADR 0018 §4, review 4.1 L3): https on the default port, no user info, and exactly the Wikidata
/// hosts or a language Wikipedia (<c>{lang}.wikipedia.org</c>, lang <c>[a-z-]{2,12}</c>).
/// </summary>
public static partial class WikimediaHosts
{
    private static readonly string[] Wikidata = ["query.wikidata.org", "www.wikidata.org", "wikidata.org"];

    public static bool IsAllowed(Uri uri)
    {
        ArgumentNullException.ThrowIfNull(uri);
        if (!uri.IsAbsoluteUri || uri.Scheme != Uri.UriSchemeHttps || !uri.IsDefaultPort || uri.UserInfo.Length > 0) return false;
        var host = uri.IdnHost.ToLowerInvariant();
        return Wikidata.Contains(host, StringComparer.Ordinal) || LanguageWikipedia().IsMatch(host);
    }

    [GeneratedRegex(@"\A[a-z-]{2,12}\.wikipedia\.org\z", RegexOptions.CultureInvariant)]
    private static partial Regex LanguageWikipedia();
}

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

/// <summary>The three phases of a Wikimedia fetch, in order: one influence query, the site links per 50 artists, one text per Wikipedia page.</summary>
public enum WikimediaFetchPhase
{
    Influences,
    SiteLinks,
    Texts,
}

/// <summary>
/// Where a Wikimedia fetch is (the owner's install: 32 minutes on one step with nothing moving). <see cref="Done"/> of <see cref="Total"/>
/// counts artists asked for their site links, or pages asked for their text; the influence query is one request and has no total.
/// <see cref="Found"/> is set once, when the phase ends: the influences, pages or texts it found.
/// </summary>
public readonly record struct WikimediaFetchReport(WikimediaFetchPhase Phase, int Done, int? Total, int? Found);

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

    /// <summary>The largest response read (the influence query answered about 10 MB on 2026-12-06; a summary a few KB).</summary>
    public const long MaxResponseBytes = 64L << 20;

    private const int MaxRedirects = 5;

    private const int EntityBatch = 50;
    private static readonly Uri Sparql = new("https://query.wikidata.org/sparql");

    /// <summary>
    /// Fetches influences between all artists with an MBID on Wikidata, and the lead sections of <paramref name="qids"/>. With
    /// <paramref name="report"/> every phase says where it is: at its start, after every request that moves its counter, and at its end with
    /// what it found. Reporting asks Wikimedia nothing: the requests, their order and the pauses between them are the same with or without it.
    /// </summary>
    public async Task<string> FetchAsync(IReadOnlyList<string> qids, string outputDirectory, CancellationToken cancellationToken,
        Func<WikimediaFetchReport, CancellationToken, Task>? report = null)
    {
        ArgumentNullException.ThrowIfNull(qids);
        report ??= static (_, _) => Task.CompletedTask;
        await report(new(WikimediaFetchPhase.Influences, 0, null, null), cancellationToken).ConfigureAwait(false);
        var influences = await FetchInfluencesAsync(cancellationToken).ConfigureAwait(false);
        LogStep(logger, "influences", influences.Count);
        await report(new(WikimediaFetchPhase.Influences, 0, null, influences.Count), cancellationToken).ConfigureAwait(false);

        var titles = await FetchSitelinksAsync(qids, cancellationToken, report).ConfigureAwait(false);
        LogStep(logger, "sitelinks", titles.Count);

        await report(new(WikimediaFetchPhase.Texts, 0, titles.Count, null), cancellationToken).ConfigureAwait(false);
        var summaries = new List<WikipediaSummary>();
        var asked = 0;
        foreach (var (qid, lang, title) in titles)
        {
            if (await FetchSummaryAsync(qid, lang, title, cancellationToken).ConfigureAwait(false) is { } summary) summaries.Add(summary);
            await report(new(WikimediaFetchPhase.Texts, ++asked, titles.Count, null), cancellationToken).ConfigureAwait(false);
        }

        LogStep(logger, "summaries", summaries.Count);
        await report(new(WikimediaFetchPhase.Texts, asked, titles.Count, summaries.Count), cancellationToken).ConfigureAwait(false);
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

    internal async Task<IReadOnlyList<(string Qid, string Language, string Title)>> FetchSitelinksAsync(IReadOnlyList<string> qids,
        CancellationToken cancellationToken, Func<WikimediaFetchReport, CancellationToken, Task>? report = null)
    {
        report ??= static (_, _) => Task.CompletedTask;
        var result = new List<(string, string, string)>();
        var sites = string.Join('|', options.Languages.Select(l => l + "wiki"));
        var artists = qids.Where(WikimediaSnapshot.IsQid).Distinct(StringComparer.Ordinal).ToList();
        var asked = 0;
        await report(new(WikimediaFetchPhase.SiteLinks, 0, artists.Count, null), cancellationToken).ConfigureAwait(false);
        foreach (var batch in artists.Chunk(EntityBatch))
        {
            asked += batch.Length;
            var uri = new Uri($"https://www.wikidata.org/w/api.php?action=wbgetentities&format=json&props=sitelinks&sitefilter={sites}&ids={string.Join('|', batch)}");
            using var doc = await SendAsync(() => new HttpRequestMessage(HttpMethod.Get, uri), "application/json", options.WikidataInterval, cancellationToken)
                .ConfigureAwait(false);
            if (doc!.RootElement.TryGetProperty("entities", out var entities))
            {
                foreach (var qid in batch)
                {
                    if (!entities.TryGetProperty(qid, out var e) || !e.TryGetProperty("sitelinks", out var links)) continue;
                    foreach (var lang in options.Languages)
                    {
                        if (links.TryGetProperty(lang + "wiki", out var link)) result.Add((qid, lang, link.GetProperty("title").GetString()!));
                    }
                }
            }

            await report(new(WikimediaFetchPhase.SiteLinks, asked, artists.Count, null), cancellationToken).ConfigureAwait(false);
        }

        await report(new(WikimediaFetchPhase.SiteLinks, asked, artists.Count, result.Count), cancellationToken).ConfigureAwait(false);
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
            using var response = await SendFollowingAsync(create, accept, cancellationToken).ConfigureAwait(false);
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
            return JsonDocument.Parse(await ReadCappedAsync(response, cancellationToken).ConfigureAwait(false));
        }
    }

    /// <summary>
    /// ADR 0018 §4 (review 4.1, L3): every hop, the first included, must go to a Wikimedia host (<see cref="WikimediaHosts"/>); redirects are
    /// followed by hand (the client must not follow them itself), at most <see cref="MaxRedirects"/>, and only for GET requests.
    /// </summary>
    private async Task<HttpResponseMessage> SendFollowingAsync(Func<HttpRequestMessage> create, string accept, CancellationToken cancellationToken)
    {
        var request = create();
        try
        {
            for (var hop = 0; ; hop++)
            {
                var uri = request.RequestUri!;
                if (!WikimediaHosts.IsAllowed(uri))
                {
                    throw new JobFailedException(JobErrorCodes.HostNotAllowed, $"Refused to contact {uri.IdnHost}: not a Wikimedia host.");
                }

                request.Headers.UserAgent.ParseAdd(options.UserAgent);
                request.Headers.Accept.ParseAdd(accept);
                var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
                if ((int)response.StatusCode is not (301 or 302 or 303 or 307 or 308) || response.Headers.Location is not { } location) return response;
                response.Dispose();
                if (hop >= MaxRedirects || request.Method != HttpMethod.Get)
                {
                    throw new JobFailedException(JobErrorCodes.SourceUnavailable, $"{uri.IdnHost}: too many redirects, or a redirected query.");
                }

                request.Dispose();
                request = new HttpRequestMessage(HttpMethod.Get, new Uri(uri, location));
            }
        }
        finally
        {
            request.Dispose();
        }
    }

    /// <summary>The body, refused above <see cref="MaxResponseBytes"/> whether or not the server announced its length.</summary>
    private static async Task<byte[]> ReadCappedAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (response.Content.Headers.ContentLength > MaxResponseBytes) throw TooLarge(response);
        var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await using (stream.ConfigureAwait(false))
        {
            using var buffer = new MemoryStream();
            var chunk = new byte[81920];
            int read;
            while ((read = await stream.ReadAsync(chunk, cancellationToken).ConfigureAwait(false)) > 0)
            {
                if (buffer.Length + read > MaxResponseBytes) throw TooLarge(response);
                buffer.Write(chunk, 0, read);
            }

            return buffer.ToArray();
        }
    }

    private static JobFailedException TooLarge(HttpResponseMessage response) => new(JobErrorCodes.FileTooLarge,
        $"{response.RequestMessage?.RequestUri?.IdnHost ?? "Wikimedia"} answered more than {Sonstellation.Application.Ops.ByteSize.Format(MaxResponseBytes)}.");

    private static string? Qid(string? entityUri)
    {
        var id = entityUri?[(entityUri.LastIndexOf('/') + 1)..];
        return id is not null && WikimediaSnapshot.IsQid(id) ? id : null;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Wikimedia fetch: {Step} = {Count}")]
    private static partial void LogStep(ILogger logger, string step, int count);
}
