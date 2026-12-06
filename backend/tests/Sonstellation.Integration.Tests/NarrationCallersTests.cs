using System.Net;
using Microsoft.AspNetCore.Http;
using Sonstellation.Api.Endpoints;
using Sonstellation.Application.Ports;

namespace Sonstellation.Integration.Tests;

// NFR-08 / NFR-06: who pays for a narration, without ever storing an address.
public sealed class NarrationCallersTests
{
    private static readonly string Key = new('k', 32);

    private static DefaultHttpContext From(string? ip)
    {
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = ip is null ? null : IPAddress.Parse(ip);
        return context;
    }

    [Fact]
    public void A_signed_in_user_pays_by_subject()
    {
        var callers = NarrationCallers.FromConfiguration(Key, allowEphemeral: false, () => throw new InvalidOperationException());
        Assert.Equal("user:abc", callers.For(new User(true, "abc"), From("10.0.0.1")).Bucket);
        Assert.Matches("^user:[0-9a-f]{64}$", callers.For(new User(true, new string('s', 91)), From(null)).Bucket);
        Assert.Equal("user:" + new string('s', 90), callers.For(new User(true, new string('s', 90)), From(null)).Bucket);
        Assert.False(callers.KeyIsEphemeral);
    }

    [Fact]
    public void An_anonymous_caller_pays_by_a_keyed_hash_of_the_address()
    {
        var callers = NarrationCallers.FromConfiguration(Key, false, () => throw new InvalidOperationException());
        var bucket = callers.For(new User(false, null), From("203.0.113.7")).Bucket;
        Assert.Matches("^anon:[0-9a-f]{32}$", bucket);
        Assert.DoesNotContain("203.0.113.7", bucket, StringComparison.Ordinal);
        Assert.Equal(bucket, callers.For(new User(false, null), From("203.0.113.7")).Bucket);
        Assert.NotEqual(bucket, callers.For(new User(false, null), From("203.0.113.8")).Bucket);
        Assert.NotEqual(bucket, NarrationCallers.FromConfiguration(Key + "x", false, () => []).For(new User(false, null), From("203.0.113.7")).Bucket);
        Assert.Matches("^anon:", callers.For(new User(true, null), From(null)).Bucket);
    }

    [Fact]
    public void An_ipv6_caller_is_bucketed_per_64_and_ipv4_mapped_per_address()
    {
        var callers = NarrationCallers.FromConfiguration(Key, false, () => []);
        var anon = new User(false, null);
        Assert.Equal(callers.For(anon, From("2001:db8:1:2::1")).Bucket, callers.For(anon, From("2001:db8:1:2:ffff:ffff:ffff:ffff")).Bucket);
        Assert.NotEqual(callers.For(anon, From("2001:db8:1:2::1")).Bucket, callers.For(anon, From("2001:db8:1:3::1")).Bucket);
        Assert.Equal(callers.For(anon, From("203.0.113.7")).Bucket, callers.For(anon, From("::ffff:203.0.113.7")).Bucket);
        Assert.NotEqual(callers.For(anon, From("203.0.113.7")).Bucket, callers.For(anon, From(null)).Bucket);
    }

    [Fact]
    public void Outside_development_the_key_is_required_and_long_enough()
    {
        Assert.Throws<InvalidOperationException>(() => NarrationCallers.FromConfiguration(null, false, () => new byte[32]));
        Assert.Throws<InvalidOperationException>(() => NarrationCallers.FromConfiguration("short", true, () => new byte[32]));
        var ephemeral = NarrationCallers.FromConfiguration("", true, () => new byte[32]);
        Assert.True(ephemeral.KeyIsEphemeral);
        Assert.Throws<ArgumentNullException>(() => NarrationCallers.FromConfiguration(null, true, null!));
    }

    private sealed record User(bool IsAuthenticated, string? Subject) : ICurrentUser
    {
        public string? Name => null;

        public string? Issuer => null;

        public bool IsAdministrator => false;
    }
}
