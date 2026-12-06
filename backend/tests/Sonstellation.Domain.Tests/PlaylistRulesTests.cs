using Sonstellation.Domain.Catalog;
using Sonstellation.Domain.Common;
using Sonstellation.Domain.Personal;

namespace Sonstellation.Domain.Tests;

/// <summary>FR-095 / D-43: rule playlist-v1 — one list per service in D-05 order, exact artist-page shapes only, rebuilt canonical URLs.</summary>
public sealed class PlaylistRulesTests
{
    private static readonly Guid A = Guid.Parse("00000000-0000-0000-0000-00000000000a");
    private static readonly Guid B = Guid.Parse("00000000-0000-0000-0000-00000000000b");

    private static ExternalLink Link(Guid artist, LinkKind kind, string url) =>
        new(new EntityRef(EntityKind.Artist, artist), kind, new Uri(url), SourceId.MusicBrainz);

    [Fact]
    public void Lists_follow_D05_order_and_map_order_and_name_the_missing()
    {
        var lists = PlaylistRules.Build([
            new PlaylistArtist(B, "Bee", [Link(B, LinkKind.Spotify, "https://open.spotify.com/artist/0123456789abcdefghijkl")]),
            new PlaylistArtist(A, "Ay", [
                Link(A, LinkKind.Spotify, "https://open.spotify.com/intl-nl/artist/ZZZZZZZZZZZZZZZZZZZZZZ"),
                Link(A, LinkKind.Deezer, "https://www.deezer.com/nl/artist/123"),
            ]),
        ]);

        Assert.Equal([PlaylistProvider.YouTube, PlaylistProvider.Spotify, PlaylistProvider.Deezer], lists.Select(l => l.Provider));
        Assert.Empty(lists[0].Entries);
        Assert.Equal([B, A], lists[0].Missing);
        Assert.Equal([B, A], lists[1].Entries.Select(e => e.Artist));
        Assert.Equal("https://open.spotify.com/artist/ZZZZZZZZZZZZZZZZZZZZZZ", lists[1].Entries[1].Page.AbsoluteUri);
        Assert.Equal([A], lists[2].Entries.Select(e => e.Artist));
        Assert.Equal([B], lists[2].Missing);
        Assert.Equal("https://www.deezer.com/artist/123", lists[2].Entries[0].Page.AbsoluteUri);
    }

    [Fact]
    public void With_several_links_of_a_kind_the_ordinally_first_valid_one_wins()
    {
        var list = PlaylistRules.Build([new PlaylistArtist(A, "Ay", [
            Link(A, LinkKind.Spotify, "https://open.spotify.com/artist/bbbbbbbbbbbbbbbbbbbbbb"),
            Link(A, LinkKind.Spotify, "https://open.spotify.com/album/aaaaaaaaaaaaaaaaaaaaaa"),
            Link(A, LinkKind.Spotify, "https://open.spotify.com/artist/cccccccccccccccccccccc"),
        ])])[1];

        Assert.Equal("https://open.spotify.com/artist/bbbbbbbbbbbbbbbbbbbbbb", Assert.Single(list.Entries).Page.AbsoluteUri);
    }

    [Theory]
    [InlineData(PlaylistProvider.YouTube, "https://www.youtube.com/channel/UCabcdefghijklmnopqrstuv", "https://www.youtube.com/channel/UCabcdefghijklmnopqrstuv")]
    [InlineData(PlaylistProvider.YouTube, "https://music.youtube.com/channel/UCabcdefghijklmnopqrstuv/", "https://www.youtube.com/channel/UCabcdefghijklmnopqrstuv")]
    [InlineData(PlaylistProvider.YouTube, "https://www.youtube.com/user/someone", null)]
    [InlineData(PlaylistProvider.YouTube, "https://evil.example/channel/UCabcdefghijklmnopqrstuv", null)]
    [InlineData(PlaylistProvider.Spotify, "http://open.spotify.com/artist/0123456789abcdefghijkl", "https://open.spotify.com/artist/0123456789abcdefghijkl")]
    [InlineData(PlaylistProvider.Spotify, "https://open.spotify.com/artist/short", null)]
    [InlineData(PlaylistProvider.Spotify, "https://spotify.com/artist/0123456789abcdefghijkl", null)]
    [InlineData(PlaylistProvider.Deezer, "https://deezer.com/artist/42", "https://www.deezer.com/artist/42")]
    [InlineData(PlaylistProvider.Deezer, "https://www.deezer.com/artist/42/top_track", null)]
    [InlineData(PlaylistProvider.Deezer, "ftp://www.deezer.com/artist/42", null)]
    public void Only_the_exact_artist_page_shape_is_accepted_and_rebuilt(PlaylistProvider provider, string url, string? expected) =>
        Assert.Equal(expected, PlaylistRules.PageOf(provider, new Uri(url))?.AbsoluteUri);

    [Fact]
    public void Link_kinds_are_not_mixed_and_wire_names_are_stable()
    {
        // A Spotify-shaped URL filed under another kind is not a Spotify entry.
        var lists = PlaylistRules.Build([new PlaylistArtist(A, "Ay", [Link(A, LinkKind.Other, "https://open.spotify.com/artist/0123456789abcdefghijkl")])]);
        Assert.All(lists, l => Assert.Empty(l.Entries));
        Assert.Equal(["youtube", "spotify", "deezer"], Enum.GetValues<PlaylistProvider>().Select(PlaylistRules.WireName));
        Assert.Equal("playlist-v1", PlaylistRules.RuleVersion);
        Assert.Null(PlaylistRules.PageOf(PlaylistProvider.Spotify, new Uri("/artist/x", UriKind.Relative)));
        Assert.Throws<ArgumentNullException>(() => PlaylistRules.Build(null!));
        Assert.Throws<ArgumentNullException>(() => PlaylistRules.PageOf(PlaylistProvider.Deezer, null!));
    }
}
