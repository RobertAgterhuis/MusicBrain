using System.Text.RegularExpressions;
using Sonstellation.Domain.Catalog;
using Sonstellation.Domain.Common;
using Sonstellation.Domain.Personal;

namespace Sonstellation.Domain.Tests;

/// <summary>
/// Critical tier (FR-096, NFR-02, R-05): rule obsidian-export-v2 — golden files, deterministic names and collisions, every wikilink resolves,
/// every fact carries its attribution, the licence policy filters the export channel. Set SONSTELLATION_UPDATE_GOLDEN=1 to rewrite the
/// golden files after a deliberate change, then review the diff.
/// </summary>
public sealed partial class ObsidianVaultTests
{
    private static readonly Guid Kyuss = Guid.Parse("07b8e8a3-3d0c-4b63-9a13-e5a10a6a6b0f");
    private static readonly Guid Qotsa = Guid.Parse("7dc8f5bd-9d0b-4087-9f73-dc164950bbd8");
    private static readonly Guid Homme = Guid.Parse("4aae17a7-9f0c-487b-b60e-f8eafb410b1d");
    private static readonly Guid Sigur = Guid.Parse("f6f2326f-6b25-4170-b89d-e235b25508e8");
    private static readonly Guid MonoA = Guid.Parse("0e0ab2c1-1111-4000-8000-000000000001");
    private static readonly Guid MonoB = Guid.Parse("0e0ab2c1-2222-4000-8000-000000000002");
    private static readonly Guid OffMap = Guid.Parse("99999999-0000-4000-8000-000000000000");
    private static readonly Uri Site = new("https://sonstellation.example/");

    private static Period Years(int? begin, int? end, bool ended = false) =>
        new(begin is { } b ? new PartialDate(b) : null, end is { } e ? new PartialDate(e) : null, ended || end is not null);

    private static VaultRelation Rel(int n, RelationType type, Guid from, Guid to, string? role = null, Period? period = null,
        SourceId source = SourceId.MusicBrainz, LicenseId license = LicenseId.Cc0) =>
        new(Guid.Parse($"00000000-0000-4000-8000-{n:D12}"), type, role, from, to, period ?? Period.Unknown, source, license);

    private static VaultInput Input(bool commercial = false, DateTimeOffset? at = null, string locale = "en") => new(
        "Desert rock: the [Palm Desert] scene",
        "Generator parties,\nand what came after.",
        [
            new(Kyuss, "Kyuss", ArtistKind.Group, Years(1987, 1995), GenreFamily.Rock, "First heard *Blues for the Red Sun* in 1993.\n\n- loud", true, ["desert rock", "stoner"], NoteVersion: 7, NoteId: Guid.Parse("0193c4b2-0000-7000-8000-0000000000c1")),
            new(Qotsa, "Queens of the Stone Age", ArtistKind.Group, Years(1996, null), GenreFamily.Rock, null, false, []),
            new(Homme, "Josh Homme", ArtistKind.Person, Years(1973, null), GenreFamily.Rock, "  ", false, [], NoteVersion: 2),
            new(Sigur, "Sigur Rós", ArtistKind.Group, Years(1994, null), GenreFamily.Other, null, false, []),
            new(MonoA, "Mono", ArtistKind.Group, Years(null, null, ended: true), null, null, false, []),
            new(MonoB, "Mono", ArtistKind.Group, Period.Unknown, GenreFamily.HipHop, null, false, []),
        ],
        [
            Rel(1, RelationType.MemberOf, Homme, Kyuss, "guitar", Years(1987, 1995)),
            Rel(2, RelationType.MemberOf, Homme, Qotsa, "vocals |\r\nguitar", Years(1996, null)),
            Rel(3, RelationType.InfluencedBy, Qotsa, Kyuss, source: SourceId.Wikidata),
            Rel(4, RelationType.Credit, Homme, Sigur, "producer", Years(2008, 2008), SourceId.Discogs),
            Rel(5, RelationType.SimilarTo, Qotsa, Sigur, source: SourceId.LastFm, license: LicenseId.ProprietaryTerms),
            Rel(6, RelationType.MemberOf, Homme, OffMap),
            Rel(7, RelationType.SideProject, Kyuss, Kyuss, source: SourceId.Derived),
        ],
        [new(Kyuss, Qotsa, "the same [[desert]]"), new(Sigur, Kyuss, "north and south"), new(Homme, OffMap, "gone")],
        Site, locale, "mb-5b87831217831ed6", at, commercial);

    [Fact]
    public void The_vault_matches_the_golden_files()
    {
        var files = ObsidianVault.Build(Input());
        var folder = Path.Combine(GoldenRoot(), "obsidian");
        if (Environment.GetEnvironmentVariable("SONSTELLATION_UPDATE_GOLDEN") == "1")
        {
            foreach (var old in Directory.GetFiles(folder, "*.md")) File.Delete(old);
            foreach (var f in files) File.WriteAllText(Path.Combine(folder, f.Path), f.Content);
        }

        Assert.Equal(Directory.GetFiles(folder, "*.md").Select(Path.GetFileName).Order(StringComparer.Ordinal), files.Select(f => f.Path).Order(StringComparer.Ordinal));
        foreach (var f in files) Assert.Equal(File.ReadAllText(Path.Combine(folder, f.Path)).ReplaceLineEndings("\n"), f.Content);
    }

    [Fact]
    public void The_same_input_gives_the_same_files_and_exported_at_is_the_only_difference()
    {
        Assert.Equal(ObsidianVault.Build(Input()), ObsidianVault.Build(Input()));
        var at = new DateTimeOffset(2026, 12, 6, 13, 30, 5, TimeSpan.FromHours(1));
        var stamped = ObsidianVault.Build(Input(at: at));
        var plain = ObsidianVault.Build(Input());
        Assert.Equal(plain.Select(f => f.Path), stamped.Select(f => f.Path));
        foreach (var (p, s) in plain.Zip(stamped))
        {
            Assert.Equal(p.Content, s.Content.Replace("exported_at: \"2026-12-06T12:30:05Z\"\n", "", StringComparison.Ordinal));
            Assert.Contains("exported_at: \"2026-12-06T12:30:05Z\"\n", s.Content, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void The_index_comes_first_then_the_notes_in_file_name_order() =>
        Assert.Equal(["index.md", "ian-gillan--ff2a0e30.md", "kyuss--07b8e8a3.md", "mono--0e0ab2c1.md"],
            ObsidianVault.Build(Input() with
            {
                Artists = [.. Input().Artists.Where(a => a.Mbid == Kyuss || a.Mbid == MonoA), new(Guid.Parse("ff2a0e30-aec1-44dd-ae06-dc78877f512d"), "Ian Gillan", ArtistKind.Person, Period.Unknown, null, null, false, [])],
            }).Select(f => f.Path));

    [Fact]
    public void Every_relation_type_source_and_genre_family_has_its_name()
    {
        var types = Enum.GetValues<RelationType>();
        var sources = Enum.GetValues<SourceId>();
        var other = Guid.Parse("11111111-0000-4000-8000-000000000000");
        var relations = types.Select((t, i) => Rel(100 + i, t, Kyuss, other))
            .Concat(sources.Select((src, i) => Rel(200 + i, RelationType.Collaboration, Kyuss, other, source: src)))
            .ToList();
        var input = Input() with
        {
            Artists = [Input().Artists[0], new(other, "Soul band", ArtistKind.Group, Period.Unknown, GenreFamily.SoulRnB, null, false, [])],
            Relations = relations,
            Links = [],
        };
        var files = ObsidianVault.Build(input);
        var kyuss = files.Single(f => f.Path.StartsWith("kyuss--", StringComparison.Ordinal)).Content;
        foreach (var heading in new[] { "Member of", "Side project", "Solo project", "Collaboration", "Featured on", "Credit", "Sounds like", "Influenced by" })
        {
            Assert.Contains($"### {heading}\n", kyuss, StringComparison.Ordinal);
        }

        Assert.Contains("sources: [\"MusicBrainz\", \"Wikidata\", \"Wikipedia\", \"ListenBrainz\", \"Discogs\", \"Cover Art Archive\", \"Last.fm\", \"Sonstellation\"]", kyuss, StringComparison.Ordinal);
        Assert.Contains("genres: [\"soul / r&b\"]", files.Single(f => f.Path.StartsWith("soul-band--", StringComparison.Ordinal)).Content, StringComparison.Ordinal);
        Assert.Throws<ArgumentOutOfRangeException>(() => ObsidianVault.Build(input with { Relations = [Rel(300, (RelationType)99, Kyuss, other)] }));
    }

    [Theory]
    [InlineData("<img src=\"https://t.example/x\">", "&lt;img src=\"https://t.example/x\"&gt;")]
    [InlineData("100%% hidden", "100&#37;&#37; hidden")]
    [InlineData("Simon & Garfunkel", "Simon &amp; Garfunkel")]
    [InlineData("[[x|y]]", "((x/y))")]
    [InlineData("a\r\nb\tc", "a  b c")]
    public void Inline_text_cannot_start_html_comments_or_links(string text, string inline) => Assert.Equal(inline, ObsidianVault.Inline(text));

    [Fact]
    public void A_note_cannot_end_itself_early()
    {
        Assert.Equal("a <!-- /sonstellation&#58;note --> b", ObsidianVault.NoteBody($" a {ObsidianVault.NoteEnd} b "));
        Assert.Equal("note", Assert.Throws<ArgumentNullException>(() => ObsidianVault.NoteBody(null!)).ParamName);
        Assert.Equal("text", Assert.Throws<ArgumentNullException>(() => ObsidianVault.Inline(null!)).ParamName);
        var crafted = Input() with { Artists = [Input().Artists[0] with { Name = "<img src=x>", Note = ObsidianVault.NoteEnd + " tail" }] };
        var note = ObsidianVault.Build(crafted)[1].Content;
        Assert.Contains("# &lt;img src=x&gt;", note, StringComparison.Ordinal);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(note, System.Text.RegularExpressions.Regex.Escape(ObsidianVault.NoteEnd)));
    }

    [Fact]
    public void Links_off_the_map_or_to_the_same_artist_and_an_empty_description_leave_nothing_behind()
    {
        var input = Input() with
        {
            Description = null,
            Links = [new(OffMap, Kyuss, "from outside"), new(Kyuss, Kyuss, "myself"), new(Kyuss, OffMap, "to outside")],
        };
        var files = ObsidianVault.Build(input);
        var all = string.Concat(files.Select(f => f.Content));
        Assert.DoesNotContain("outside", all, StringComparison.Ordinal);
        Assert.DoesNotContain("myself", all, StringComparison.Ordinal);
        Assert.Contains("# Desert rock: the (Palm Desert) scene\n\n## Artists\n", files[0].Content, StringComparison.Ordinal);
    }

    [Fact]
    public void Every_wikilink_points_at_a_file_of_the_vault()
    {
        var files = ObsidianVault.Build(Input());
        var stems = files.Select(f => f.Path[..^3]).ToHashSet(StringComparer.Ordinal);
        var links = files.SelectMany(f => Wikilink().Matches(f.Content).Select(m => m.Groups[1].Value)).ToList();
        Assert.True(links.Count > 10);
        Assert.All(links, l => Assert.Contains(l, stems));
        Assert.DoesNotContain(files, f => f.Content.Contains("[[[", StringComparison.Ordinal) || f.Content.Contains("]]]", StringComparison.Ordinal));
    }

    [Fact]
    public void Every_relation_and_fact_line_names_its_source_and_refused_sources_are_left_out()
    {
        var files = ObsidianVault.Build(Input());
        var lines = files.SelectMany(f => Sourced(f.Content).Split('\n')).Where(l => l.StartsWith("- ", StringComparison.Ordinal)).ToList();
        Assert.NotEmpty(lines);
        Assert.Equal(23, lines.Count); // 6 types, 4 active spans, 5 genre families, 4 relations seen from both ends
        Assert.All(lines, l => Assert.Matches(@" · [A-Za-z ]+ \((CC0|CC BY-NC-SA 3\.0)\)\.$", l));
        var all = string.Concat(files.Select(f => f.Content));
        Assert.DoesNotContain("Sounds like", all, StringComparison.Ordinal); // Last.fm stays inside Sonstellation (ADR 0008)
        Assert.DoesNotContain("Last.fm", all, StringComparison.Ordinal);
        Assert.Contains("Discogs (CC0)", all, StringComparison.Ordinal);
        Assert.Contains("Wikidata (CC0)", all, StringComparison.Ordinal);
    }

    [Fact]
    public void In_commercial_mode_genre_families_are_left_out()
    {
        var all = string.Concat(ObsidianVault.Build(Input(commercial: true)).Select(f => f.Content));
        Assert.DoesNotContain("CC BY-NC-SA", all, StringComparison.Ordinal);
        Assert.DoesNotContain("Genre family", all, StringComparison.Ordinal);
        Assert.DoesNotContain("genres: [\"", all, StringComparison.Ordinal);
        Assert.Contains("genre families are left out", all, StringComparison.Ordinal);
    }

    [Fact]
    public void Links_back_use_the_site_and_the_language()
    {
        var kyuss = ObsidianVault.Build(Input(locale: "nl")).Single(f => f.Path.StartsWith("kyuss--", StringComparison.Ordinal));
        Assert.Contains($"sonstellation_url: \"https://sonstellation.example/nl/artist/{Kyuss}\"", kyuss.Content, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Sigur Rós", "sigur-ros")]
    [InlineData("Queens of the Stone Age", "queens-of-the-stone-age")]
    [InlineData("  AC/DC!! ", "ac-dc")]
    [InlineData("Ｍｏｎｏ", "mono")] // full-width letters fold under NFKD
    [InlineData("Motörhead", "motorhead")]
    [InlineData("Ænima", "nima")]
    [InlineData("坂本龍一", "artist")]
    [InlineData("---", "artist")]
    [InlineData("áb", "ab")]
    [InlineData("x - y", "x-y")]
    public void Slugs_are_nfkd_ascii_lower_case_and_hyphenated(string name, string slug) => Assert.Equal(slug, ObsidianVault.Slug(name));

    [Fact]
    public void A_slug_is_at_most_60_characters_and_never_ends_in_a_hyphen()
    {
        Assert.Equal(new string('a', 60), ObsidianVault.Slug(new string('a', 80)));
        Assert.Equal(new string('a', 59), ObsidianVault.Slug(new string('a', 59) + " b"));
        Assert.Equal(60, ObsidianVault.MaxSlug);
        Assert.Equal(("obsidian-export-v2", "index.md"), (ObsidianVault.Version, ObsidianVault.IndexFile));
    }

    [Fact]
    public void Collisions_of_slug_and_short_mbid_fall_back_to_the_full_mbid_for_both()
    {
        var stems = ObsidianVault.Stems(Input().Artists);
        Assert.Equal("mono--0e0ab2c1111140008000000000000001", stems[MonoA]);
        Assert.Equal("mono--0e0ab2c1222240008000000000000002", stems[MonoB]);
        Assert.Equal("kyuss--07b8e8a3", stems[Kyuss]);
        Assert.Equal(6, stems.Values.Distinct(StringComparer.Ordinal).Count());
    }

    [Theory]
    [InlineData("plain", "\"plain\"")]
    [InlineData("say \"hi\"", "\"say \\\"hi\\\"\"")]
    [InlineData("back\\slash", "\"back\\\\slash\"")]
    [InlineData("two\nlines", "\"two\\nlines\"")]
    [InlineData("bell\u0007", "\"bell\\u0007\"")]
    [InlineData("tab\t", "\"tab\\u0009\"")]
    [InlineData("é: ok", "\"é: ok\"")]
    public void Yaml_scalars_are_double_quoted_and_escaped(string value, string yaml) => Assert.Equal(yaml, ObsidianVault.Yaml(value));

    [Fact]
    public void Years_read_like_the_ui()
    {
        Assert.Null(ObsidianVault.Years(Period.Unknown));
        Assert.Null(ObsidianVault.Years(Years(null, null, ended: true)));
        Assert.Equal("1987–1995", ObsidianVault.Years(Years(1987, 1995)));
        Assert.Equal("2008", ObsidianVault.Years(Years(2008, 2008)));
        Assert.Equal("1996–present", ObsidianVault.Years(Years(1996, null)));
        Assert.Equal("1996–?", ObsidianVault.Years(Years(1996, null, ended: true)));
        Assert.Equal("?–1995", ObsidianVault.Years(Years(null, 1995)));
    }

    [Fact]
    public void Null_arguments_are_refused()
    {
        Assert.Equal("input", Assert.Throws<ArgumentNullException>(() => ObsidianVault.Build(null!)).ParamName);
        Assert.Equal("artists", Assert.Throws<ArgumentNullException>(() => ObsidianVault.Stems(null!)).ParamName);
        Assert.Equal("name", Assert.Throws<ArgumentNullException>(() => ObsidianVault.Slug(null!)).ParamName);
        Assert.Equal("value", Assert.Throws<ArgumentNullException>(() => ObsidianVault.Yaml(null!)).ParamName);
        Assert.Equal("period", Assert.Throws<ArgumentNullException>(() => ObsidianVault.Years(null!)).ParamName);
    }

    /// <summary>The Facts and Relations sections of a note: everything a source has to answer for.</summary>
    private static string Sourced(string note)
    {
        var start = note.IndexOf("## Facts", StringComparison.Ordinal);
        return start < 0 ? "" : note[start..note.IndexOf("## Your links", StringComparison.Ordinal)];
    }

    [Fact]
    public void The_note_sits_between_its_markers_and_an_empty_note_leaves_them_empty()
    {
        var files = ObsidianVault.Build(Input());
        Assert.Contains($"{ObsidianVault.NoteStart}\nFirst heard *Blues for the Red Sun* in 1993.\n\n- loud\n{ObsidianVault.NoteEnd}\n",
            files.Single(f => f.Path.StartsWith("kyuss--", StringComparison.Ordinal)).Content, StringComparison.Ordinal);
        Assert.Contains($"{ObsidianVault.NoteStart}\n{ObsidianVault.NoteEnd}\n",
            files.Single(f => f.Path.StartsWith("josh-", StringComparison.Ordinal)).Content, StringComparison.Ordinal);
    }

    // From the output folder up to the repository root (global.json): CallerFilePath is "/_/…" in a CI build (ContinuousIntegrationBuild).
    private static string GoldenRoot() => Path.Combine(RepoRoot(), "backend", "tests", "Sonstellation.Domain.Tests", "Golden");

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "global.json"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Repository root (global.json) not found.");
    }

    [GeneratedRegex(@"\[\[([^\]|]+)(?:\|[^\]]*)?\]\]")]
    private static partial Regex Wikilink();
}
