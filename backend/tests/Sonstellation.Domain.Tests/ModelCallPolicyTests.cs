using Sonstellation.Domain.Narration;

namespace Sonstellation.Domain.Tests;

// ADR 0007 §7 / NFR-08, Critical tier: MC/DC over price known, quota left, cap left (and the order of the answers).
public sealed class ModelCallPolicyTests
{
    [Fact]
    public void Allowed_when_priced_under_quota_and_under_cap() =>
        Assert.Equal(CallDecision.Allowed, ModelCallPolicy.MayCallModel(new UsageSnapshot(4, 10m), 5, 25m, 1m));

    [Fact]
    public void Unknown_price_fails_closed_even_with_room_left() =>
        Assert.Equal(CallDecision.PriceUnknown, ModelCallPolicy.MayCallModel(new UsageSnapshot(0, 0m), 5, 25m, null));

    [Fact]
    public void Unknown_price_is_reported_before_the_quota() =>
        Assert.Equal(CallDecision.PriceUnknown, ModelCallPolicy.MayCallModel(new UsageSnapshot(9, 99m), 5, 25m, null));

    [Fact]
    public void Quota_reached_at_exactly_the_daily_number() =>
        Assert.Equal(CallDecision.QuotaReached, ModelCallPolicy.MayCallModel(new UsageSnapshot(5, 0m), 5, 25m, 1m));

    [Fact]
    public void Quota_is_reported_before_the_cap() =>
        Assert.Equal(CallDecision.QuotaReached, ModelCallPolicy.MayCallModel(new UsageSnapshot(5, 25m), 5, 25m, 1m));

    [Fact]
    public void A_zero_quota_switches_narration_off() =>
        Assert.Equal(CallDecision.QuotaReached, ModelCallPolicy.MayCallModel(new UsageSnapshot(0, 0m), 0, 25m, 0m));

    [Fact]
    public void Cap_counts_this_calls_reservation() =>
        Assert.Equal(CallDecision.CapReached, ModelCallPolicy.MayCallModel(new UsageSnapshot(0, 24.5m), 5, 25m, 0.6m));

    [Fact]
    public void Landing_exactly_on_the_cap_is_allowed() =>
        Assert.Equal(CallDecision.Allowed, ModelCallPolicy.MayCallModel(new UsageSnapshot(0, 24.5m), 5, 25m, 0.5m));

    [Fact]
    public void Usage_is_required() => Assert.Throws<ArgumentNullException>(() => ModelCallPolicy.MayCallModel(null!, 5, 25m, 1m));
}

public sealed class ModelPriceTests
{
    private static readonly ModelPrice Sonnet = new("claude-sonnet-5-5", 2m, 10m);

    [Fact]
    public void Cost_is_tokens_times_price_per_million() => Assert.Equal(0.012m, Sonnet.Cost(1_000, 1_000));

    [Fact]
    public void Cost_rounds_up_to_a_hundredth_of_a_cent() => Assert.Equal(0.0001m, Sonnet.Cost(1, 0));

    [Fact]
    public void An_exact_amount_is_not_rounded_up() => Assert.Equal(0.0002m, Sonnet.Cost(100, 0));

    [Fact]
    public void No_tokens_cost_nothing() => Assert.Equal(0m, Sonnet.Cost(0, 0));

    [Fact]
    public void Negative_token_counts_are_refused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Sonnet.Cost(-1, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => Sonnet.Cost(0, -1));
    }
}

public sealed class NarrationCacheKeyTests
{
    private static NarrationCacheKey Key(string model = "m", string language = "en") =>
        NarrationCacheKey.For("path", "p1", "mb-1", "anthropic", model, "narration-v1", language);

    [Fact]
    public void Same_input_gives_the_same_key() => Assert.Equal(Key(), Key());

    [Fact]
    public void Key_is_64_lower_hex() => Assert.Matches("^[0-9a-f]{64}$", Key().Value);

    [Fact]
    public void Each_field_changes_the_key()
    {
        string[] base_ = ["path", "p1", "mb-1", "anthropic", "m", "narration-v1", "en"];
        var reference = Key();
        for (var i = 0; i < base_.Length; i++)
        {
            var changed = (string[])base_.Clone();
            changed[i] += "x";
            Assert.NotEqual(reference, NarrationCacheKey.For(changed[0], changed[1], changed[2], changed[3], changed[4], changed[5], changed[6]));
        }
    }

    [Fact]
    public void A_field_with_a_line_break_is_refused() =>
        Assert.Throws<ArgumentException>(() => NarrationCacheKey.For("path", "p1\nmb-1", "x", "anthropic", "m", "narration-v1", "en"));

    [Fact]
    public void An_empty_field_is_refused() => Assert.Throws<ArgumentException>(() => Key(model: " "));

    [Fact]
    public void Key_prints_as_its_value() => Assert.Equal(Key().Value, Key().ToString());
}
