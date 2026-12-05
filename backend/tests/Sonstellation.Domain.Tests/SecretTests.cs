using System.Text.Json;
using Sonstellation.Domain.Common;

namespace Sonstellation.Domain.Tests;

/// <summary>ADR 0009 §3 (Critical tier): a secret never renders, compares in constant time and hints only for long values.</summary>
public sealed class SecretTests
{
    private const string Long = "sk-ant-api03-abcdefghijWXYZ";

    [Fact]
    public void Never_renders_through_ToString_interpolation_or_a_serializer()
    {
        var secret = Secret.Create(Long);

        Assert.Equal("***", secret.ToString());
        Assert.Equal("key ***", $"key {secret}");
        Assert.DoesNotContain("abcdefghij", JsonSerializer.Serialize(secret), StringComparison.Ordinal);
        Assert.DoesNotContain("abcdefghij", JsonSerializer.Serialize(new { secret }), StringComparison.Ordinal);
    }

    [Fact]
    public void Reveal_gives_the_trimmed_value() => Assert.Equal(Long, Secret.Create($"  {Long}\n").Reveal());

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Empty_values_are_refused(string value) =>
        Assert.StartsWith("A secret cannot be empty.", Assert.Throws<ArgumentException>(() => Secret.Create(value)).Message, StringComparison.Ordinal);

    [Fact]
    public void Values_beyond_the_maximum_are_refused()
    {
        Assert.Equal(Secret.MaxLength, Secret.Create(new string('a', Secret.MaxLength)).Reveal().Length);
        Assert.StartsWith($"A secret has at most {Secret.MaxLength} characters.",
            Assert.Throws<ArgumentException>(() => Secret.Create(new string('a', Secret.MaxLength + 1))).Message, StringComparison.Ordinal);
        Assert.Throws<ArgumentNullException>(() => Secret.Create(null!));
    }

    [Fact]
    public void Hint_is_the_last_four_characters_from_twenty_characters_on()
    {
        Assert.Null(Secret.Create(new string('x', Secret.HintMinimumLength - 1)).Hint);
        Assert.Equal("WXYZ", Secret.Create(new string('x', Secret.HintMinimumLength - 4) + "WXYZ").Hint);
        Assert.Equal("WXYZ", Secret.Create(Long).Hint);
    }

    [Fact]
    public void Equality_is_by_value_and_hashes_reveal_nothing()
    {
        var a = Secret.Create(Long);

        Assert.True(a.Equals(Secret.Create(Long)));
        Assert.True(a.Equals((object)Secret.Create(Long)));
        Assert.False(a.Equals(Secret.Create(Long + "1")));
        Assert.False(a.Equals(Secret.Create("other")));
        Assert.False(a.Equals(null));
        Assert.False(a.Equals((object)Long));
        Assert.Equal(Secret.Create("one").GetHashCode(), Secret.Create("two").GetHashCode());
    }
}
