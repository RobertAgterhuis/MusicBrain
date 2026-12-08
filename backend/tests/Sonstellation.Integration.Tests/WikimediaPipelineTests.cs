using Microsoft.Extensions.DependencyInjection;
using Sonstellation.Domain.Catalog;
using Sonstellation.Infrastructure.Ingest.MusicBrainz;
using Sonstellation.Infrastructure.Ingest.Wikimedia;

namespace Sonstellation.Integration.Tests;

/// <summary>ADR 0014 / R-04 / ADR 0008: Wikimedia snapshot onto the MusicBrainz fixture catalog (synthetic snapshot, real QIDs).</summary>
[Trait("Category", "Docker")]
public sealed class WikimediaPipelineTests(CatalogDatabase db) : IClassFixture<CatalogDatabase>, IAsyncLifetime
{
    private const string KingsX = "c8f5272e-8a94-4807-9099-70181e92fc46";
    private const string DreamTheater = "28503ab7-8bf2-4666-a7bd-2644bfc7cb1d";

    private ImportResult _first = null!;

    public async Task InitializeAsync()
    {
        await db.Services.GetRequiredService<MusicBrainzPipeline>().RunAsync(FixturePath.MusicBrainz, CancellationToken.None);
        _first = await db.Services.GetRequiredService<WikimediaPipeline>().RunAsync(FixturePath.Wikimedia, CancellationToken.None);
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task Influences_link_resolved_artists_with_the_wikidata_confidence_rules()
    {
        Assert.Equal(3L, await db.ScalarAsync<long>("SELECT count(*) FROM catalog.relation WHERE source = 'Wikidata'"));
        Assert.Equal(0.9, await db.ScalarAsync<double>(
            $"SELECT confidence FROM catalog.relation WHERE source = 'Wikidata' AND from_id = '{DreamTheater}' AND to_id = '{KingsX}' AND type = 'influenced_by'"));
        Assert.Equal(0.7, await db.ScalarAsync<double>(
            "SELECT confidence FROM catalog.relation WHERE source = 'Wikidata' AND source_record_id = 'Q1243718-P737-Q4991503'"));
    }

    [Fact]
    public async Task Self_loops_and_unknown_qids_are_dropped() =>
        Assert.Equal(0L, await db.ScalarAsync<long>(
            "SELECT count(*) FROM catalog.relation WHERE source = 'Wikidata' AND (from_id = to_id OR source_record_id LIKE '%Q999999999%')"));

    [Fact]
    public async Task Sql_ids_equal_relation_id_for_wikidata()
    {
        var expected = RelationId.For(SourceId.Wikidata, "Q162586-P737-Q175514", RelationType.InfluencedBy).Value;

        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM catalog.relation WHERE id = '{expected}'"));
    }

    [Fact]
    public async Task Bios_are_stored_per_language_with_revision_url_and_licence()
    {
        Assert.Equal(2L, await db.ScalarAsync<long>(
            $"SELECT count(*) FROM catalog.artist_text WHERE artist_mbid = '{KingsX}' AND license = 'CC-BY-SA-4.0' AND revision_id <> '' AND url LIKE 'https://%'"));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM catalog.artist_text WHERE title = 'Nobody'"));
    }

    [Fact]
    public async Task A_second_run_changes_nothing_and_the_data_version_names_both_sources()
    {
        var second = await db.Services.GetRequiredService<WikimediaPipeline>().RunAsync(FixturePath.Wikimedia, CancellationToken.None);

        Assert.All(second.Counts, c => Assert.Equal((0L, 0L, 0L), (c.Inserted, c.Updated, c.Deleted)));
        Assert.Equal(_first.DataVersion, second.DataVersion);
        Assert.Matches(@"^mb-[0-9a-f]{16}\+wm-[0-9a-f]{16}\.[0-9a-f]{8}$", second.DataVersion);
    }

    [Fact]
    public async Task The_import_ends_by_vacuuming_and_analysing_the_catalogue_tables_it_writes()
    {
        // D-56: this import runs while the app is in use, and the closing maintenance is a Discogs download and import away.
        var before = await MusicBrainzPipelineTests.MaintenanceCountsAsync(db);

        await db.Services.GetRequiredService<WikimediaPipeline>().RunAsync(FixturePath.Wikimedia, CancellationToken.None);

        var after = await MusicBrainzPipelineTests.MaintenanceCountsAsync(db);
        Assert.Equal(["catalog.artist_text", "catalog.relation"], WikimediaPipeline.CatalogTables.Order());
        Assert.All(WikimediaPipeline.CatalogTables, table => Assert.Equal((table, 1L, 1L),
            (table, after[table].Vacuums - before[table].Vacuums, after[table].Analyses - before[table].Analyses)));
    }

    [Fact]
    public async Task Musicbrainz_reimport_leaves_wikidata_relations_alone()
    {
        await db.Services.GetRequiredService<MusicBrainzPipeline>().RunAsync(FixturePath.MusicBrainz, CancellationToken.None);

        Assert.Equal(3L, await db.ScalarAsync<long>("SELECT count(*) FROM catalog.relation WHERE source = 'Wikidata'"));
    }
}
