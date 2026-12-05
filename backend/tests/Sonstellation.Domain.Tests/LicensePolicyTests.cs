using Sonstellation.Domain.Catalog;
using Sonstellation.Domain.Licensing;

namespace Sonstellation.Domain.Tests;

/// <summary>Critical tier (R-05): one case per condition outcome (MC/DC) of <see cref="LicensePolicy.Decide"/>.</summary>
public sealed class LicensePolicyTests
{
    [Theory]
    [InlineData(Channel.UiDisplay, true)]
    [InlineData(Channel.PlaylistExport, true)]
    [InlineData(Channel.AiPrompt, false)]
    public void Cc0_is_allowed_everywhere_also_in_commercial_mode(Channel channel, bool commercial)
    {
        var d = LicensePolicy.Decide(SourceId.MusicBrainz, LicenseId.Cc0, channel, commercial);

        Assert.True(d.Allowed);
        Assert.False(d.ShareAlike);
        Assert.Equal("MusicBrainz (CC0).", d.AttributionText);
    }

    [Fact]
    public void Derived_relations_credit_their_musicbrainz_origin() =>
        Assert.Contains("MusicBrainz", LicensePolicy.Decide(SourceId.Derived, LicenseId.Cc0, Channel.UiDisplay, false).AttributionText!, StringComparison.Ordinal);

    [Theory]
    [InlineData(Channel.UiDisplay)]
    [InlineData(Channel.ApiResponse)]
    [InlineData(Channel.ObsidianExport)]
    [InlineData(Channel.AiPrompt)]
    public void Wikipedia_text_is_allowed_with_attribution_and_share_alike(Channel channel)
    {
        var d = LicensePolicy.Decide(SourceId.Wikipedia, LicenseId.CcBySa40, channel, commercialMode: true);

        Assert.True(d.Allowed);
        Assert.True(d.ShareAlike);
        Assert.Equal("https://creativecommons.org/licenses/by-sa/4.0/", d.LicenseUrl!.ToString());
        Assert.Contains("Wikipedia", d.AttributionText!, StringComparison.Ordinal);
    }

    [Fact]
    public void Wikipedia_text_never_goes_into_a_playlist() =>
        Assert.False(LicensePolicy.Decide(SourceId.Wikipedia, LicenseId.CcBySa40, Channel.PlaylistExport, false).Allowed);

    [Fact]
    public void Non_commercial_genres_are_allowed_while_non_commercial()
    {
        var d = LicensePolicy.Decide(SourceId.MusicBrainz, LicenseId.CcByNcSa30, Channel.ApiResponse, commercialMode: false);

        Assert.True(d.Allowed);
        Assert.True(d.ShareAlike);
        Assert.Equal("https://creativecommons.org/licenses/by-nc-sa/3.0/", d.LicenseUrl!.ToString());
    }

    [Fact]
    public void Non_commercial_genres_are_refused_in_commercial_mode() =>
        Assert.False(LicensePolicy.Decide(SourceId.MusicBrainz, LicenseId.CcByNcSa30, Channel.ApiResponse, commercialMode: true).Allowed);

    [Fact]
    public void Non_commercial_genres_never_go_to_a_streaming_service() =>
        Assert.False(LicensePolicy.Decide(SourceId.MusicBrainz, LicenseId.CcByNcSa30, Channel.PlaylistExport, commercialMode: false).Allowed);

    [Theory]
    [InlineData(Channel.UiDisplay)]
    [InlineData(Channel.ApiResponse)]
    public void Lastfm_is_shown_on_own_surfaces_while_non_commercial(Channel channel)
    {
        var d = LicensePolicy.Decide(SourceId.LastFm, LicenseId.ProprietaryTerms, channel, commercialMode: false);

        Assert.True(d.Allowed);
        Assert.Equal("Powered by Last.fm.", d.AttributionText);
    }

    [Theory]
    [InlineData(Channel.ObsidianExport)]
    [InlineData(Channel.AiPrompt)]
    [InlineData(Channel.PlaylistExport)]
    public void Lastfm_never_leaves_own_surfaces(Channel channel) =>
        Assert.False(LicensePolicy.Decide(SourceId.LastFm, LicenseId.ProprietaryTerms, channel, commercialMode: false).Allowed);

    [Fact]
    public void Lastfm_is_refused_in_commercial_mode() =>
        Assert.False(LicensePolicy.Decide(SourceId.LastFm, LicenseId.ProprietaryTerms, Channel.UiDisplay, commercialMode: true).Allowed);

    [Theory]
    [InlineData(SourceId.ListenBrainz)]
    [InlineData(SourceId.CoverArtArchive)]
    public void Other_proprietary_content_is_not_a_data_source(SourceId source) =>
        Assert.False(LicensePolicy.Decide(source, LicenseId.ProprietaryTerms, Channel.UiDisplay, commercialMode: false).Allowed);

    [Fact]
    public void Every_source_and_licence_combination_gives_a_decision_with_a_reason()
    {
        foreach (var s in Enum.GetValues<SourceId>())
            foreach (var l in Enum.GetValues<LicenseId>())
                foreach (var c in Enum.GetValues<Channel>())
                    foreach (var commercial in new[] { false, true })
                    {
                        var d = LicensePolicy.Decide(s, l, c, commercial);
                        Assert.False(string.IsNullOrEmpty(d.Reason));
                        Assert.Equal(d.Allowed, d.AttributionText is not null);
                    }
    }

    [Theory]
    [InlineData(SourceId.MusicBrainz, "MusicBrainz (CC0).")]
    [InlineData(SourceId.Wikidata, "Wikidata (CC0).")]
    [InlineData(SourceId.Wikipedia, "Wikipedia (CC0).")]
    [InlineData(SourceId.ListenBrainz, "ListenBrainz (CC0).")]
    [InlineData(SourceId.Discogs, "Discogs (CC0).")]
    [InlineData(SourceId.CoverArtArchive, "Cover Art Archive (CC0).")]
    [InlineData(SourceId.LastFm, "Last.fm (CC0).")]
    [InlineData(SourceId.Derived, "Derived by Sonstellation from MusicBrainz relations (CC0).")]
    public void Cc0_attribution_names_the_source(SourceId source, string expected) =>
        Assert.Equal(expected, LicensePolicy.Decide(source, LicenseId.Cc0, Channel.UiDisplay, false).AttributionText);

    [Fact]
    public void Share_alike_attributions_name_the_source_and_licence()
    {
        Assert.Equal("Text: Wikipedia, CC BY-SA 4.0.", LicensePolicy.Decide(SourceId.Wikipedia, LicenseId.CcBySa40, Channel.UiDisplay, false).AttributionText);
        Assert.Equal("Text: Sonstellation, CC BY-SA 4.0.", LicensePolicy.Decide(SourceId.Derived, LicenseId.CcBySa40, Channel.UiDisplay, false).AttributionText);
        Assert.Equal("MusicBrainz (CC BY-NC-SA 3.0).", LicensePolicy.Decide(SourceId.MusicBrainz, LicenseId.CcByNcSa30, Channel.UiDisplay, false).AttributionText);
    }

    [Fact]
    public void Lastfm_terms_are_not_share_alike() =>
        Assert.False(LicensePolicy.Decide(SourceId.LastFm, LicenseId.ProprietaryTerms, Channel.UiDisplay, false).ShareAlike);

    [Fact]
    public void A_refusal_carries_no_obligations()
    {
        var d = LicensePolicy.Decide(SourceId.MusicBrainz, LicenseId.CcByNcSa30, Channel.UiDisplay, commercialMode: true);

        Assert.False(d.Allowed);
        Assert.False(d.ShareAlike);
        Assert.Null(d.LicenseUrl);
    }

    [Fact]
    public void An_unknown_licence_is_never_silently_allowed() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => LicensePolicy.Decide(SourceId.MusicBrainz, (LicenseId)999, Channel.UiDisplay, false));

    [Fact]
    public void An_unknown_source_never_gets_an_attribution_text() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => LicensePolicy.Decide((SourceId)999, LicenseId.CcBySa40, Channel.UiDisplay, false));
}
