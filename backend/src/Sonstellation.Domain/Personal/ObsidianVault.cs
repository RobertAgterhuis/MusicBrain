using System.Globalization;
using System.Text;
using Sonstellation.Domain.Catalog;
using Sonstellation.Domain.Common;
using Sonstellation.Domain.Licensing;

namespace Sonstellation.Domain.Personal;

/// <summary>
/// An artist of the map as the vault needs it, with the owner's note, favourite flag and tags. <see cref="NoteId"/> and <see cref="NoteVersion"/>
/// identify the note at export, written as <c>note_id</c> and <c>note_version</c> so a re-import can tell whether the note changed in
/// Sonstellation since (FR-097).
/// </summary>
public sealed record VaultArtist(Guid Mbid, string Name, ArtistKind Kind, Period LifeSpan, GenreFamily? GenreFamily, string? Note, bool Favourite,
    IReadOnlyList<string> Tags, int? NoteVersion = null, Guid? NoteId = null);

/// <summary>A sourced relation between two artists of the map.</summary>
public sealed record VaultRelation(Guid Id, RelationType Type, string? Role, Guid From, Guid To, Period Period, SourceId Source, LicenseId License);

/// <summary>A personal link (FR-093) between two artists of the map.</summary>
public sealed record VaultLink(Guid A, Guid B, string Label);

/// <summary>Everything one export reads. <see cref="ExportedAt"/> null leaves <c>exported_at</c> out, so the same map gives the same bytes.</summary>
public sealed record VaultInput(
    string MapName, string? Description, IReadOnlyList<VaultArtist> Artists, IReadOnlyList<VaultRelation> Relations, IReadOnlyList<VaultLink> Links,
    Uri SiteUrl, string Locale, string DataVersion, DateTimeOffset? ExportedAt, bool CommercialMode);

public sealed record VaultFile(string Path, string Content);

/// <summary>
/// FR-096, rule <c>obsidian-export-v2</c> (Critical tier, NFR-02; v2 adds <c>note_version</c> and <c>note_id</c> to the frontmatter for FR-097): a map as an Obsidian vault — one Markdown note per artist named
/// <c>{slug}--{short-mbid}.md</c> (slug: NFKD, ASCII letters and digits, lower case, hyphens, at most 60; short MBID: the first 8 hex digits,
/// the full 32 when two artists would share a name), YAML frontmatter, the owner's note, sourced facts with attribution, relations as
/// wikilinks grouped by type, the owner's links in their own section, and an index note. Only artists on the map get a file and every
/// wikilink points at one of them. Facts the licence policy refuses for the export channel are left out. Pure: same input, same files.
/// </summary>
public static class ObsidianVault
{
    public const string Version = "obsidian-export-v2";
    public const int MaxSlug = 60;
    public const string IndexFile = "index.md";

    /// <summary>The owner's note sits between these two comments (hidden in Obsidian's reading view) so a re-import finds it exactly (FR-097).</summary>
    public const string NoteStart = "<!-- sonstellation:note -->";

    public const string NoteEnd = "<!-- /sonstellation:note -->";

    public static IReadOnlyList<VaultFile> Build(VaultInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var stems = Stems(input.Artists);
        var names = input.Artists.ToDictionary(a => a.Mbid, a => a.Name);
        var genre = LicensePolicy.Decide(SourceId.MusicBrainz, LicenseId.CcByNcSa30, Channel.ObsidianExport, input.CommercialMode);
        var relations = input.Relations
            .Where(r => stems.ContainsKey(r.From) && stems.ContainsKey(r.To) && r.From != r.To)
            .Select(r => (Relation: r, Licence: LicensePolicy.Decide(r.Source, r.License, Channel.ObsidianExport, input.CommercialMode)))
            .Where(r => r.Licence.Allowed)
            .OrderBy(r => r.Relation.Type).ThenBy(r => r.Relation.Id)
            .ToList();
        var links = input.Links.Where(l => stems.ContainsKey(l.A) && stems.ContainsKey(l.B) && l.A != l.B).ToList();

        var files = new List<VaultFile> { new(IndexFile, Index(input, stems, genre.Allowed)) };
        files.AddRange(input.Artists
            .OrderBy(a => stems[a.Mbid], StringComparer.Ordinal)
            .Select(artist => new VaultFile($"{stems[artist.Mbid]}.md", Note(input, artist, stems, names, genre, relations, links))));

        return files;
    }

    /// <summary>The file name without ".md" for each artist; collisions of slug and short MBID fall back to the full MBID for every member.</summary>
    public static IReadOnlyDictionary<Guid, string> Stems(IReadOnlyList<VaultArtist> artists)
    {
        ArgumentNullException.ThrowIfNull(artists);
        return artists
            .GroupBy(a => $"{Slug(a.Name)}--{Hex(a.Mbid)[..8]}", StringComparer.Ordinal)
            .SelectMany(g => g.Count() == 1 ? g.Select(a => (a.Mbid, Stem: g.Key)) : g.Select(a => (a.Mbid, Stem: $"{Slug(a.Name)}--{Hex(a.Mbid)}")))
            .ToDictionary(x => x.Mbid, x => x.Stem);
    }

    /// <summary>NFKD, ASCII letters and digits kept (lower case), every other run becomes one hyphen; "artist" when nothing is left.</summary>
    public static string Slug(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        var slug = new StringBuilder();
        foreach (var c in name.Normalize(NormalizationForm.FormKD))
        {
            if (char.IsAsciiLetterOrDigit(c)) slug.Append(char.ToLowerInvariant(c));
            else if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark && slug.Length > 0 && slug[^1] != '-') slug.Append('-');
        }

        var text = slug.ToString().Trim('-');
        // Stryker disable once Equality : at exactly MaxSlug characters the cut keeps everything and the text never ends in a hyphen here.
        if (text.Length > MaxSlug) text = text[..MaxSlug].TrimEnd('-');
        return text.Length == 0 ? "artist" : text;
    }

    /// <summary>A YAML double-quoted scalar: backslash, quote and every control character escaped.</summary>
    public static string Yaml(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var text = new StringBuilder("\"");
        foreach (var c in value)
        {
            text.Append(c switch
            {
                '\\' => @"\\",
                '"' => "\\\"",
                '\n' => @"\n",
                _ when char.IsControl(c) => $"\\u{(int)c:X4}",
                _ => c.ToString(),
            });
        }

        return text.Append('"').ToString();
    }

    /// <summary>"1983–1988", "1983" (one year), "1983–present", "?–1988", "1983–?" (ended, end unknown); null when nothing is known.</summary>
    public static string? Years(Period period)
    {
        ArgumentNullException.ThrowIfNull(period);
        if (period.Begin is null && period.End is null) return null;
        if (period.Begin is { } b && period.End is { } e && b.Year == e.Year) return b.Year.ToString(CultureInfo.InvariantCulture);
        var end = period.End?.Year.ToString(CultureInfo.InvariantCulture) ?? (period.Ended ? "?" : "present");
        return $"{period.Begin?.Year.ToString(CultureInfo.InvariantCulture) ?? "?"}–{end}";
    }

    private static string Index(VaultInput input, IReadOnlyDictionary<Guid, string> stems, bool genreAllowed)
    {
        var md = new StringBuilder();
        md.Append("---\n");
        md.Append(CultureInfo.InvariantCulture, $"map: {Yaml(input.MapName)}\n");
        md.Append(CultureInfo.InvariantCulture, $"artists: {input.Artists.Count}\n");
        md.Append(CultureInfo.InvariantCulture, $"export_rule: {Yaml(Version)}\n");
        md.Append(CultureInfo.InvariantCulture, $"license_policy: {Yaml(LicensePolicy.Version)}\n");
        md.Append(CultureInfo.InvariantCulture, $"data_version: {Yaml(input.DataVersion)}\n");
        if (input.ExportedAt is { } at) md.Append(CultureInfo.InvariantCulture, $"exported_at: {Yaml(at.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture))}\n");
        md.Append("---\n\n");
        md.Append(CultureInfo.InvariantCulture, $"# {Inline(input.MapName)}\n\n");
        if (!string.IsNullOrWhiteSpace(input.Description)) md.Append(CultureInfo.InvariantCulture, $"{input.Description.Trim()}\n\n");
        md.Append("## Artists\n\n");
        foreach (var a in input.Artists) md.Append(CultureInfo.InvariantCulture, $"- [[{stems[a.Mbid]}|{Inline(a.Name)}]]\n");
        md.Append("\n## Sources\n\n");
        md.Append("Facts come from MusicBrainz (CC0), Wikidata (CC0), Discogs (CC0) and relations derived from them by Sonstellation; ");
        md.Append(genreAllowed ? "genre families from MusicBrainz tags (CC BY-NC-SA 3.0). " : "genre families are left out. ");
        md.Append("Each note names the source of every fact.\n");
        return md.ToString();
    }

    private static string Note(
        VaultInput input, VaultArtist artist, IReadOnlyDictionary<Guid, string> stems, Dictionary<Guid, string> names, LicenseDecision genre,
        IReadOnlyList<(VaultRelation Relation, LicenseDecision Licence)> relations, IReadOnlyList<VaultLink> links)
    {
        var mine = relations.Where(r => r.Relation.From == artist.Mbid || r.Relation.To == artist.Mbid).ToList();
        var years = Years(artist.LifeSpan);
        var showGenre = genre.Allowed && artist.GenreFamily is not null;
        var sources = mine.Select(r => r.Relation.Source).Union([SourceId.MusicBrainz]).Order().Select(SourceName).ToList();

        var musicBrainz = LicensePolicy.Decide(SourceId.MusicBrainz, LicenseId.Cc0, Channel.ObsidianExport, input.CommercialMode).AttributionText;
        var md = new StringBuilder();
        md.Append("---\n");
        md.Append(CultureInfo.InvariantCulture, $"mbid: {Yaml(artist.Mbid.ToString())}\n");
        if (artist.NoteVersion is { } noteVersion && !string.IsNullOrWhiteSpace(artist.Note))
        {
            md.Append(CultureInfo.InvariantCulture, $"note_version: {noteVersion}\n");
            if (artist.NoteId is { } noteId) md.Append(CultureInfo.InvariantCulture, $"note_id: {Yaml(noteId.ToString())}\n");
        }

        md.Append(CultureInfo.InvariantCulture, $"type: {Yaml(Kind(artist.Kind))}\n");
        if (years is not null) md.Append(CultureInfo.InvariantCulture, $"years: {Yaml(years)}\n");
        md.Append(showGenre ? $"genres: [{Yaml(Genre(artist.GenreFamily!.Value))}]\n" : "genres: []\n");
        md.Append(CultureInfo.InvariantCulture, $"sources: [{string.Join(", ", sources.Select(Yaml))}]\n");
        if (artist.Tags.Count > 0) md.Append(CultureInfo.InvariantCulture, $"tags: [{string.Join(", ", artist.Tags.Select(t => Yaml(t.Replace(' ', '-'))))}]\n");
        if (artist.Favourite) md.Append("favourite: true\n");
        md.Append(CultureInfo.InvariantCulture, $"sonstellation_url: {Yaml(new Uri(input.SiteUrl, $"/{input.Locale}/artist/{artist.Mbid}").ToString())}\n");
        if (input.ExportedAt is { } at) md.Append(CultureInfo.InvariantCulture, $"exported_at: {Yaml(at.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture))}\n");
        md.Append("---\n\n");
        md.Append(CultureInfo.InvariantCulture, $"# {Inline(artist.Name)}\n\n");

        md.Append("## Your notes\n\n");
        md.Append(CultureInfo.InvariantCulture, $"{NoteStart}\n{(string.IsNullOrWhiteSpace(artist.Note) ? "" : $"{NoteBody(artist.Note)}\n")}{NoteEnd}\n\n");

        md.Append("## Facts\n\n");
        md.Append(CultureInfo.InvariantCulture, $"- Type: {Kind(artist.Kind)} · {musicBrainz}\n");
        if (years is not null) md.Append(CultureInfo.InvariantCulture, $"- Active: {years} · {musicBrainz}\n");
        if (showGenre) md.Append(CultureInfo.InvariantCulture, $"- Genre family: {Genre(artist.GenreFamily!.Value)} · {genre.AttributionText}\n");
        md.Append('\n');

        md.Append("## Relations\n\n");
        if (mine.Count == 0) md.Append("_No sourced relations with other artists on this map._\n\n");
        foreach (var group in mine.GroupBy(r => r.Relation.Type))
        {
            md.Append(CultureInfo.InvariantCulture, $"### {TypeName(group.Key)}\n\n");
            foreach (var (r, licence) in group)
            {
                var outgoing = r.From == artist.Mbid;
                var other = outgoing ? r.To : r.From;
                var details = new[] { r.Role, Years(r.Period) }.Where(d => !string.IsNullOrWhiteSpace(d)).ToList();
                md.Append(CultureInfo.InvariantCulture, $"- {(outgoing ? "→" : "←")} [[{stems[other]}|{Inline(names[other])}]]");
                if (details.Count > 0) md.Append(CultureInfo.InvariantCulture, $" ({Inline(string.Join(", ", details))})");
                md.Append(CultureInfo.InvariantCulture, $" · {licence.AttributionText}\n");
            }

            md.Append('\n');
        }

        var personal = links.Where(l => l.A == artist.Mbid || l.B == artist.Mbid).Select(l => (Other: l.A == artist.Mbid ? l.B : l.A, l.Label))
            .OrderBy(l => stems[l.Other], StringComparer.Ordinal).ToList();
        md.Append("## Your links\n\n");
        if (personal.Count == 0) md.Append("_None._\n");
        foreach (var (other, label) in personal)
        {
            md.Append(CultureInfo.InvariantCulture, $"- [[{stems[other]}|{Inline(names[other])}]] — “{Inline(label)}” (your own link, not a source)\n");
        }

        md.Append(CultureInfo.InvariantCulture, $"\nPart of [[index|{Inline(input.MapName)}]].\n");
        return md.ToString();
    }

    /// <summary>
    /// Catalogue or label text on one line that cannot open or close a wikilink or alias (brackets and pipes become plain characters), start
    /// inline HTML or an entity (security review of slice 3.5: a crafted artist name could load a remote image), or open an Obsidian comment.
    /// </summary>
    public static string Inline(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return string.Concat(text.Select(c => c switch
        {
            '[' => "(",
            ']' => ")",
            '|' => "/",
            '\n' or '\r' or '\t' => " ",
            '<' => "&lt;",
            '>' => "&gt;",
            '&' => "&amp;",
            '%' => "&#37;",
            _ => c.ToString(),
        }));
    }

    /// <summary>The owner's note as written, except that text looking like a marker is defused so the note's end stays unambiguous (FR-097).</summary>
    public static string NoteBody(string note)
    {
        ArgumentNullException.ThrowIfNull(note);
        return note.Trim().Replace("sonstellation:note", "sonstellation&#58;note", StringComparison.Ordinal);
    }

    private static string Hex(Guid id) => id.ToString("N");

    private static string Kind(ArtistKind kind) => kind.ToString().ToLowerInvariant();

    private static string Genre(GenreFamily family) => family switch
    {
        GenreFamily.HipHop => "hip hop",
        GenreFamily.SoulRnB => "soul / r&b",
        _ => family.ToString().ToLowerInvariant(),
    };

    private static string TypeName(RelationType type) => type switch
    {
        RelationType.MemberOf => "Member of",
        RelationType.SideProject => "Side project",
        RelationType.SoloProject => "Solo project",
        RelationType.Collaboration => "Collaboration",
        RelationType.FeaturedOn => "Featured on",
        RelationType.Credit => "Credit",
        RelationType.SimilarTo => "Sounds like",
        RelationType.InfluencedBy => "Influenced by",
        _ => throw new ArgumentOutOfRangeException(nameof(type)),
    };

    private static string SourceName(SourceId source) => source switch
    {
        SourceId.MusicBrainz => "MusicBrainz",
        SourceId.Wikidata => "Wikidata",
        SourceId.Wikipedia => "Wikipedia",
        SourceId.ListenBrainz => "ListenBrainz",
        SourceId.Discogs => "Discogs",
        SourceId.CoverArtArchive => "Cover Art Archive",
        SourceId.LastFm => "Last.fm",
        _ => "Sonstellation",
    };
}
