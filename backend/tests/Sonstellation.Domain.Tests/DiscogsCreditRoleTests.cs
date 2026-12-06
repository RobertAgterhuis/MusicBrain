using Sonstellation.Domain.Catalog;

namespace Sonstellation.Domain.Tests;

// D-27, rule discogs-credit-role-v1.
public sealed class DiscogsCreditRoleTests
{
    [Theory]
    [InlineData("Bass", CreditCategory.Performer)]
    [InlineData("Guitar [Lead], Guitar [Rhythm]", CreditCategory.Performer)]
    [InlineData("Vocals", CreditCategory.Performer)]
    [InlineData("Drums [Uncredited]", CreditCategory.Performer)]
    [InlineData("Featuring", CreditCategory.Performer)]
    [InlineData("Producer", CreditCategory.Producer)]
    [InlineData("Co-producer", CreditCategory.Producer)]
    [InlineData("Remix", CreditCategory.Producer)]
    [InlineData("Engineer", CreditCategory.Engineer)]
    [InlineData("Recorded By", CreditCategory.Engineer)]
    [InlineData("Mixed By", CreditCategory.Engineer)]
    [InlineData("Written-By", CreditCategory.Writer)]
    [InlineData("Lyrics By", CreditCategory.Writer)]
    [InlineData("Arranged By [Strings]", CreditCategory.Writer)]
    [InlineData("Music By", CreditCategory.Writer)]
    public void A_musical_role_has_one_category(string role, CreditCategory expected) =>
        Assert.Equal([expected], DiscogsCreditRole.Classify(role));

    [Theory]
    [InlineData("Design")]
    [InlineData("Artwork [Cover]")]
    [InlineData("Photography By")]
    [InlineData("Liner Notes")]
    [InlineData("Mastered By")]
    [InlineData("Lacquer Cut By")]
    [InlineData("Management")]
    [InlineData("A&R")]
    [InlineData("Executive-Producer")]
    [InlineData("Directed By")]
    [InlineData("Other [Thanks]")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void A_non_musical_role_gives_nothing(string? role) => Assert.Empty(DiscogsCreditRole.Classify(role));

    [Fact]
    public void Several_roles_give_their_distinct_categories_in_enum_order() =>
        Assert.Equal(
            [CreditCategory.Performer, CreditCategory.Writer, CreditCategory.Producer],
            DiscogsCreditRole.Classify("Producer, Written-By, Bass, Vocals, Design"));

    [Fact]
    public void Details_in_brackets_never_decide_the_category() =>
        // "[Mastered]" inside the brackets must not make a guitarist non-musical.
        Assert.Equal([CreditCategory.Performer], DiscogsCreditRole.Classify("Guitar [Mastered Tone]"));

    [Fact]
    public void Case_does_not_matter() => Assert.Equal(DiscogsCreditRole.Classify("PRODUCER"), DiscogsCreditRole.Classify("producer"));

    [Fact]
    public void The_rule_has_a_version() => Assert.Equal("discogs-credit-role-v1", DiscogsCreditRole.RuleVersion);
}
