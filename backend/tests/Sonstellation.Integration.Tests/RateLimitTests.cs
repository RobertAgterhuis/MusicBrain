using System.Net;
using Microsoft.AspNetCore.Hosting;

namespace Sonstellation.Integration.Tests;

// NFR-05: a caller outside the trusted proxy networks cannot escape its rate-limit partition by sending X-Forwarded-For.
[Trait("Category", "Docker")]
public sealed class RateLimitTests(ApiFactory api) : IClassFixture<ApiFactory>
{
    [Fact]
    public async Task Spoofed_forwarded_for_from_an_untrusted_peer_does_not_open_a_new_partition()
    {
        await using var factory = api.WithWebHostBuilder(b => b.UseSetting("RateLimiting:PermitPerMinutePerIp", "2"));
        using var client = factory.CreateReader();

        var statuses = new List<HttpStatusCode>();
        for (var i = 1; i <= 3; i++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, new Uri("/api/v1/search?q=Kings", UriKind.Relative));
            request.Headers.Add("X-Forwarded-For", $"203.0.113.{i}");
            using var response = await client.SendAsync(request);
            statuses.Add(response.StatusCode);
        }

        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.TooManyRequests], statuses);
    }

    [Fact]
    public async Task The_shared_map_read_has_its_own_tighter_window_d41()
    {
        await using var factory = api.WithWebHostBuilder(b => b.UseSetting("RateLimiting:SharedPermitPerMinutePerIp", "2"));
        using var client = factory.CreateClient();
        var statuses = new List<HttpStatusCode>();
        for (var i = 0; i < 3; i++)
        {
            using var response = await client.GetAsync(new Uri("/api/v1/shared/maps/AAAAAAAAAAAAAAAAAAAAAA", UriKind.Relative));
            statuses.Add(response.StatusCode);
        }

        Assert.Equal([HttpStatusCode.NotFound, HttpStatusCode.NotFound, HttpStatusCode.TooManyRequests], statuses);
        using var reader = factory.CreateReader();
        using var other = await reader.GetAsync(new Uri("/api/v1/search?q=Kings", UriKind.Relative));
        Assert.Equal(HttpStatusCode.OK, other.StatusCode);
    }
}
