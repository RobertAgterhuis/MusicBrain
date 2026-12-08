using System.Net;
using Sonstellation.Api.Endpoints;

namespace Sonstellation.Integration.Tests;

// The network a rate-limit window counts for. D-57: this is all that is left of the anonymous AI bucket — the ledger bucket itself is the
// token subject or nothing (OwnAiServiceTests in the application tests).
public sealed class ClientNetworkTests
{
    [Theory]
    [InlineData("203.0.113.7", "203.0.113.7")]
    [InlineData("::ffff:203.0.113.7", "203.0.113.7")]
    [InlineData("2001:db8:1:2::1", "2001:db8:1:2::/64")]
    [InlineData("2001:db8:1:2:ffff:ffff:ffff:ffff", "2001:db8:1:2::/64")]
    [InlineData("2001:db8:1:3::1", "2001:db8:1:3::/64")]
    public void An_ipv6_client_counts_per_64_and_ipv4_or_ipv4_mapped_per_address(string address, string network) =>
        Assert.Equal(network, ClientNetwork.Of(IPAddress.Parse(address)));

    [Fact]
    public void An_unknown_peer_is_one_window() => Assert.Equal("unknown", ClientNetwork.Of(null));
}
