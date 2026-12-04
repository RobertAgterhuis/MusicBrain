using Sonstellation.Domain.Catalog;

namespace Sonstellation.Domain.Tests;

public sealed class GenreFamiliesTests
{
    [Theory]
    [InlineData("progressive metal", GenreFamily.Metal)]      // metal beats progressive (rock)
    [InlineData("rap metal", GenreFamily.Metal)]              // metal beats rap
    [InlineData("pop punk", GenreFamily.Punk)]                // punk beats pop
    [InlineData("post-punk", GenreFamily.Punk)]               // "punk" as a word inside post-punk
    [InlineData("grunge", GenreFamily.Rock)]
    [InlineData("stoner rock", GenreFamily.Rock)]
    [InlineData("hip hop", GenreFamily.HipHop)]
    [InlineData("trip hop", GenreFamily.Electronic)]          // not hip hop: "hip hop" is not in "trip hop"
    [InlineData("funk metal", GenreFamily.Metal)]
    [InlineData("funk", GenreFamily.SoulRnB)]
    [InlineData("dub", GenreFamily.Reggae)]
    [InlineData("dubstep", GenreFamily.Electronic)]           // whole word: "dub" does not match "dubstep"
    [InlineData("bossa nova", GenreFamily.Jazz)]
    [InlineData("baroque", GenreFamily.Classical)]
    [InlineData("synth-pop", GenreFamily.Electronic)]
    [InlineData("k-pop", GenreFamily.World)]
    [InlineData("  Hard Rock  ", GenreFamily.Rock)]           // trimmed, case-insensitive
    [InlineData("demo", GenreFamily.Other)]                   // "emo" only as a whole word
    [InlineData("polka", GenreFamily.Other)]
    public void Classifies_by_the_first_matching_rule(string genre, GenreFamily expected) =>
        Assert.Equal(expected, GenreFamilies.Classify(genre));

    [Fact]
    public void Classification_is_versioned() => Assert.Equal("genre-family-v1", GenreFamilies.Version);
}
