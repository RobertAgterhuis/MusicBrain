using Sonstellation.Domain.Catalog;

namespace Sonstellation.Domain.Licensing;

/// <summary>Where sourced content goes (ADR 0008 §4).</summary>
public enum Channel { UiDisplay, ApiResponse, ObsidianExport, AiPrompt, PlaylistExport }

/// <summary>The outcome of <see cref="LicensePolicy.Decide"/>: whether the content may go to the channel, and with which obligations.</summary>
public sealed record LicenseDecision(bool Allowed, string? AttributionText, Uri? LicenseUrl, bool ShareAlike, string Reason)
{
    public static LicenseDecision Refused(string reason) => new(false, null, null, false, reason);
}

/// <summary>
/// R-05 / NFR-07 / ADR 0008 §4–5, Critical tier: a pure function, tested per condition (MC/DC) and mutation-gated.
/// Version <see cref="Version"/> is recorded with exports and narrations so an output can be traced to the policy that allowed it.
/// </summary>
public static class LicensePolicy
{
    public const string Version = "license-policy-v1";

    private static readonly Uri Cc0Url = new("https://creativecommons.org/publicdomain/zero/1.0/");
    private static readonly Uri CcBySa40Url = new("https://creativecommons.org/licenses/by-sa/4.0/");
    private static readonly Uri CcByNcSa30Url = new("https://creativecommons.org/licenses/by-nc-sa/3.0/");

    public static LicenseDecision Decide(SourceId source, LicenseId license, Channel channel, bool commercialMode) => license switch
    {
        // CC0: free everywhere; attribution is a courtesy we still render (FR-042).
        LicenseId.Cc0 => new(true, Courtesy(source), Cc0Url, false, "CC0"),

        // CC BY-SA 4.0 (Wikipedia text): attribution + share-alike. A playlist description on a streaming service cannot carry the
        // attribution and licence, so text never goes there.
        LicenseId.CcBySa40 when channel == Channel.PlaylistExport => LicenseDecision.Refused("CC BY-SA text cannot carry its attribution in a playlist."),
        LicenseId.CcBySa40 => new(true, $"Text: {Name(source)}, CC BY-SA 4.0.", CcBySa40Url, true, "CC BY-SA 4.0"),

        // CC BY-NC-SA 3.0 (MusicBrainz tags/genres, replication packets): only while non-commercial, never handed to a third-party service.
        LicenseId.CcByNcSa30 when commercialMode => LicenseDecision.Refused("Non-commercial licence; commercial mode is on."),
        LicenseId.CcByNcSa30 when channel == Channel.PlaylistExport => LicenseDecision.Refused("Non-commercial data is not passed to a streaming service."),
        LicenseId.CcByNcSa30 => new(true, $"{Name(source)} (CC BY-NC-SA 3.0).", CcByNcSa30Url, true, "CC BY-NC-SA 3.0"),

        // Proprietary terms: only Last.fm is a data source, only shown in our own UI (and the API that feeds it), only non-commercial.
        LicenseId.ProprietaryTerms when source != SourceId.LastFm => LicenseDecision.Refused("Not a data source (embeds/export only)."),
        LicenseId.ProprietaryTerms when commercialMode => LicenseDecision.Refused("Last.fm terms are non-commercial; commercial mode is on."),
        LicenseId.ProprietaryTerms when channel is not (Channel.UiDisplay or Channel.ApiResponse) =>
            LicenseDecision.Refused("Last.fm data stays inside Sonstellation's own surfaces."),
        LicenseId.ProprietaryTerms => new(true, "Powered by Last.fm.", new Uri("https://www.last.fm/api/tos"), false, "Last.fm terms"),

        _ => throw new ArgumentOutOfRangeException(nameof(license)),
    };

    private static string Courtesy(SourceId source) => source == SourceId.Derived
        ? "Derived by Sonstellation from MusicBrainz relations (CC0)."
        : $"{Name(source)} (CC0).";

    private static string Name(SourceId source) => source switch
    {
        SourceId.MusicBrainz => "MusicBrainz",
        SourceId.Wikidata => "Wikidata",
        SourceId.Wikipedia => "Wikipedia",
        SourceId.ListenBrainz => "ListenBrainz",
        SourceId.Discogs => "Discogs",
        SourceId.CoverArtArchive => "Cover Art Archive",
        SourceId.LastFm => "Last.fm",
        SourceId.Derived => "Sonstellation",
        _ => throw new ArgumentOutOfRangeException(nameof(source)),
    };
}
