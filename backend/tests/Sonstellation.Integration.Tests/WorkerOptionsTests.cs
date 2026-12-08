using Microsoft.Extensions.Configuration;
using Sonstellation.Infrastructure.Ingest.Jobs;

namespace Sonstellation.Integration.Tests;

/// <summary>
/// Slice 4.2 (ADR 0018): <c>Worker__FixtureOrigin</c> points the worker at the end-to-end fixture server instead of MusicBrainz and Discogs. It
/// is accepted only in the Testing environment, and then the download allow-list opens exactly that origin.
/// </summary>
public sealed class WorkerOptionsTests
{
    private static IConfiguration Config(string? fixture) =>
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Worker:FixtureOrigin"] = fixture, ["Worker:DataRoot"] = "/data" }).Build();

    [Theory]
    [InlineData("Production")]
    [InlineData("Development")]
    [InlineData("testing")] // the name must match exactly
    [InlineData("")]
    public void A_fixture_origin_outside_the_Testing_environment_stops_the_worker(string environment)
    {
        var refused = Assert.Throws<InvalidOperationException>(() => WorkerOptions.FromConfiguration(Config("http://fixtures:8080/"), environment));
        Assert.Contains("Testing", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Without_a_fixture_origin_the_real_sources_are_used_in_every_environment()
    {
        foreach (var environment in new[] { "Production", "Testing" })
        {
            var options = WorkerOptions.FromConfiguration(Config(null), environment);
            Assert.Null(options.FixtureOrigin);
            Assert.Equal(new WorkerOptions { DataRoot = "/data" }.MusicBrainzBaseUri, options.MusicBrainzBaseUri);
            Assert.Equal(new WorkerOptions { DataRoot = "/data" }.DiscogsBaseUri, options.DiscogsBaseUri);
        }
    }

    [Fact]
    public void In_Testing_the_fixture_origin_replaces_both_sources_and_is_the_only_extra_host()
    {
        var options = WorkerOptions.FromConfiguration(Config("http://fixtures:8080/"), WorkerOptions.TestingEnvironment);
        using var http = new HttpClient();
        var downloader = new SourceDownloader(http, options);

        Assert.Equal(new Uri("http://fixtures:8080/musicbrainz/"), options.MusicBrainzBaseUri);
        Assert.Equal(new Uri("http://fixtures:8080/discogs/"), options.DiscogsBaseUri);
        Assert.True(downloader.IsAllowed(new Uri("http://fixtures:8080/musicbrainz/LATEST")));
        Assert.False(downloader.IsAllowed(new Uri("http://fixtures:8081/musicbrainz/LATEST"))); // another port is another service
        Assert.False(downloader.IsAllowed(new Uri("https://fixtures/musicbrainz/LATEST")));
        Assert.False(downloader.IsAllowed(new Uri("http://evil.example/musicbrainz/LATEST")));
        Assert.False(downloader.IsAllowed(new Uri("http://user:pw@fixtures:8080/x")));
    }

    [Theory]
    [InlineData("http://fixtures:8080/path/")]
    [InlineData("http://fixtures:8080/?x=1")]
    [InlineData("http://user:pw@fixtures:8080/")]
    [InlineData("ftp://fixtures/")]
    [InlineData("fixtures:8080")]
    public void Only_a_plain_http_origin_is_a_fixture_origin(string text) =>
        Assert.Throws<InvalidOperationException>(() => WorkerOptions.FromConfiguration(Config(text), WorkerOptions.TestingEnvironment));
}
