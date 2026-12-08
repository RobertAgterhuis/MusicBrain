using Sonstellation.Domain.Personal;

namespace Sonstellation.Domain.Tests;

/// <summary>Critical tier (D-57): rule own-ai-key-v1 — where a user's own key may be used, what a key looks like and the user's own monthly cap.</summary>
public sealed class OwnAiKeyTests
{
    private static readonly AiKeyBinding Anthropic = AiKeyBinding.For("anthropic", null);
    private static readonly AiKeyBinding Ollama = AiKeyBinding.For("openai-compatible", "http://localhost:11434/v1");

    [Fact]
    public void A_binding_is_the_provider_and_its_endpoint_and_no_base_url_is_the_empty_endpoint()
    {
        Assert.Equal(new AiKeyBinding("anthropic", ""), Anthropic);
        Assert.Equal(new AiKeyBinding("openai-compatible", "http://localhost:11434/v1"), Ollama);
        Assert.Throws<ArgumentException>(() => AiKeyBinding.For(" ", null));
        Assert.Throws<ArgumentNullException>(() => AiKeyBinding.For(null!, null));
    }

    [Fact]
    public void No_stored_key_is_not_set() => Assert.Equal(OwnAiKeyState.NotSet, OwnAiKey.StateOf(null, Anthropic));

    [Fact]
    public void A_key_entered_for_the_current_endpoint_is_usable()
    {
        Assert.Equal(OwnAiKeyState.Usable, OwnAiKey.StateOf(AiKeyBinding.For("anthropic", null), Anthropic));
        Assert.Equal(OwnAiKeyState.Usable, OwnAiKey.StateOf(AiKeyBinding.For("openai-compatible", "http://localhost:11434/v1"), Ollama));
    }

    [Theory]
    [InlineData("openai-compatible", "")] // another provider, same (empty) endpoint
    [InlineData("anthropic", "https://elsewhere.example/v1")] // same provider, another endpoint
    public void A_key_entered_for_another_provider_or_endpoint_is_never_usable(string provider, string endpoint) =>
        Assert.Equal(OwnAiKeyState.OtherEndpoint, OwnAiKey.StateOf(new AiKeyBinding(provider, endpoint), Anthropic));

    [Fact]
    public void An_endpoint_is_compared_exactly_as_the_administrator_wrote_it()
    {
        // The administrator's own key was cleared on any change of the text; a user's key follows the same line (ADR 0009 §3).
        Assert.Equal(OwnAiKeyState.OtherEndpoint, OwnAiKey.StateOf(AiKeyBinding.For("openai-compatible", "http://LOCALHOST:11434/v1"), Ollama));
        Assert.Equal(OwnAiKeyState.OtherEndpoint, OwnAiKey.StateOf(AiKeyBinding.For("openai-compatible", "http://localhost:11434/v1/"), Ollama));
        Assert.Throws<ArgumentNullException>(() => OwnAiKey.StateOf(Anthropic, null!));
    }

    [Theory]
    [InlineData("sk-ant-REDACTED", true)]
    [InlineData("k", true)]
    [InlineData("~!", true)] // the first and last visible ASCII characters
    [InlineData("", false)]
    [InlineData(null, false)]
    [InlineData("two words", false)] // a space
    [InlineData("line\nbreak", false)] // a header must never carry a line break
    [InlineData("tab\there", false)]
    [InlineData("sleutel-é", false)] // outside ASCII
    [InlineData("del\u007f", false)]
    public void A_key_is_visible_ascii_without_spaces(string? key, bool expected) => Assert.Equal(expected, OwnAiKey.IsWellFormed(key));

    [Fact]
    public void A_key_has_at_most_500_characters()
    {
        Assert.True(OwnAiKey.IsWellFormed(new string('a', OwnAiKey.MaxLength)));
        Assert.False(OwnAiKey.IsWellFormed(new string('a', OwnAiKey.MaxLength + 1)));
        Assert.Equal(500, OwnAiKey.MaxLength);
    }

    [Theory]
    [InlineData("0", true)]
    [InlineData("5", true)]
    [InlineData("0.01", true)]
    [InlineData("1000", true)]
    [InlineData("1000.01", false)]
    [InlineData("-0.01", false)]
    [InlineData("1.005", false)] // more than two decimals
    public void A_monthly_cap_is_between_zero_and_the_maximum_in_whole_cents(string cap, bool expected) =>
        Assert.Equal(expected, OwnAiKey.IsValidCap(decimal.Parse(cap, System.Globalization.CultureInfo.InvariantCulture)));

    [Fact]
    public void The_default_cap_is_five_euro_and_the_rule_has_a_version()
    {
        Assert.Equal(5m, OwnAiKey.DefaultMonthlyCapEur);
        Assert.Equal(1_000m, OwnAiKey.MaxMonthlyCapEur);
        Assert.True(OwnAiKey.IsValidCap(OwnAiKey.DefaultMonthlyCapEur));
        Assert.Equal("own-ai-key-v1", OwnAiKey.RuleVersion);
    }
}
