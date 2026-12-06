using System.Collections.Concurrent;
using System.Diagnostics;
using Sonstellation.Infrastructure.Observability;

namespace Sonstellation.Integration.Tests;

/// <summary>D-41: a share token never reaches a stored span (the token is the authorisation to see the map).</summary>
[Trait("Category", "Docker")]
public sealed class TelemetryRedactionTests(ApiFactory api) : IClassFixture<ApiFactory>
{
    private const string Token = "ab_-ab_-ab_-ab_-ab_-cd"; // 22 characters of the base64url alphabet

    [Theory]
    [InlineData("/api/v1/shared/maps/" + Token, "/api/v1/shared/maps/{token}")]
    [InlineData("/en/shared/" + Token + "?x=1", "/en/shared/{token}?x=1")]
    [InlineData("/api/v1/shared/maps/short", "/api/v1/shared/maps/short")]
    [InlineData("/api/v1/artists/c8f5272e-8a94-4807-9099-70181e92fc46", "/api/v1/artists/c8f5272e-8a94-4807-9099-70181e92fc46")]
    [InlineData(null, null)]
    public void Tokens_are_replaced_by_a_placeholder(string? input, string? expected) =>
        Assert.Equal(expected, TelemetryRedaction.RedactShareTokens(input));

    [Fact]
    public async Task The_server_span_of_a_shared_map_read_carries_no_token()
    {
        var stopped = new ConcurrentBag<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = s => s.Name == "Microsoft.AspNetCore",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = stopped.Add,
        };
        ActivitySource.AddActivityListener(listener);

        using var response = await api.CreateClient().GetAsync(new Uri("/api/v1/shared/maps/" + Token, UriKind.Relative));

        // The listener is process-wide, so spans of other tests' shared-map reads may be here too: every one of them must be clean.
        var spans = stopped.Where(a => a.GetTagItem("url.path") is string p && p.Contains("/shared/maps/", StringComparison.Ordinal)).ToList();
        Assert.NotEmpty(spans);
        Assert.All(spans, span =>
        {
            Assert.Equal("/api/v1/shared/maps/{token}", span.GetTagItem("url.path"));
            Assert.DoesNotContain(span.TagObjects, t => t.Value is string v && v.Contains(Token, StringComparison.Ordinal));
            Assert.DoesNotContain(Token, span.DisplayName, StringComparison.Ordinal);
        });
    }
}
