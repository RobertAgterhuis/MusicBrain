using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Sonstellation.Integration.Tests;

// NFR-05: a caller outside the trusted proxy networks cannot escape its rate-limit partition by sending X-Forwarded-For.
public sealed class RateLimitTests
{
    [Fact]
    public async Task Spoofed_forwarded_for_from_an_untrusted_peer_does_not_open_a_new_partition()
    {
        await using var factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(b => b.UseSetting("RateLimiting:PermitPerMinutePerIp", "2"));
        using var client = factory.CreateClient();

        var statuses = new List<HttpStatusCode>();
        for (var i = 1; i <= 3; i++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, new Uri("/api/v1/search?q=Kings", UriKind.Relative));
            request.Headers.Add("X-Forwarded-For", $"203.0.113.{i}");
            using var response = await client.SendAsync(request);
            statuses.Add(response.StatusCode);
        }

        Assert.Equal([HttpStatusCode.NotImplemented, HttpStatusCode.NotImplemented, HttpStatusCode.TooManyRequests], statuses);
    }
}
