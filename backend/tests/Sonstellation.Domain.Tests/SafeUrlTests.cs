using Sonstellation.Domain.Common;

namespace Sonstellation.Domain.Tests;

public sealed class SafeUrlTests
{
    [Theory]
    [InlineData("https://www.kingsxrocks.com/")]
    [InlineData("http://example.org/band")]
    [InlineData("  https://open.spotify.com/artist/abc  ")]
    public void Absolute_http_urls_are_accepted(string text) => Assert.True(SafeUrl.TryCreate(text, out _));

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("JavaScript:alert(1)")]
    [InlineData("data:text/html,<script>alert(1)</script>")]
    [InlineData("vbscript:msgbox(1)")]
    [InlineData("ftp://example.org/")]
    [InlineData("//example.org/protocol-relative")]
    [InlineData("/relative/path")]
    [InlineData("https://user:pass@example.org/")]
    [InlineData("")]
    [InlineData(null)]
    public void Anything_else_is_refused(string? text)
    {
        Assert.False(SafeUrl.TryCreate(text, out var url));
        Assert.Null(url);
    }
}
