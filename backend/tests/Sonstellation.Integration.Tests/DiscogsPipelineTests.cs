using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Sonstellation.Domain.Catalog;
using Sonstellation.Domain.Paths;
using Sonstellation.Infrastructure.Catalog;
using Sonstellation.Infrastructure.Ingest;
using Sonstellation.Infrastructure.Ingest.Discogs;
using Sonstellation.Infrastructure.Ingest.MusicBrainz;

namespace Sonstellation.Integration.Tests;

/// <summary>ADR 0017 / D-27 / R-03 / R-04: the synthetic Discogs releases fixture onto the MusicBrainz fixture catalog.</summary>
[Trait("Category", "Docker")]
public sealed class DiscogsPipelineTests(CatalogDatabase db) : IClassFixture<CatalogDatabase>, IAsyncLifetime
{
    private const string Kyuss = "ea0f2a37-7007-4217-a812-396227f5013a";
    private const string BrantBjork = "9c17713b-14f7-47ee-b0ba-87802d186aab";
    private const string Qotsa = "7dc8f5bd-9d0b-4087-9f73-dc164950bbd8";
    private const string Mudhoney = "e675295a-1efe-4247-aa3b-53b78d0cdffc";
    private const string Nirvana = "5b11f4ce-a62d-471e-81fc-a69a8278c7da";
    private const string FooFighters = "67f66c07-6e61-4026-ade5-7e782fad3a5d";
    private const string Melvins = "9ccfbc94-a4f4-42f7-b6f5-d903ab77cccb";

    private ImportResult _first = null!;

    public async Task InitializeAsync()
    {
        await db.Services.GetRequiredService<MusicBrainzPipeline>().RunAsync(FixturePath.MusicBrainz, CancellationToken.None);
        _first = await db.Services.GetRequiredService<DiscogsPipeline>().RunAsync(FixturePath.Discogs, CancellationToken.None);
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task Musical_credits_become_artist_level_credit_relations()
    {
        Assert.Equal(4L, await db.ScalarAsync<long>("SELECT count(*) FROM catalog.relation WHERE source = 'Discogs'"));
        Assert.Equal(1L, await Count(Melvins, Nirvana, "performer", "begin_year = 1989 AND end_year = 1991 AND ended"));
        Assert.Equal(1L, await Count(Melvins, Nirvana, "writer", "begin_year = 1989 AND end_year = 1989"));
        Assert.Equal(1L, await Count(Mudhoney, Qotsa, "producer", "begin_year = 2000"));
        Assert.Equal(1L, await Count(FooFighters, Nirvana, "engineer", "begin_year IS NULL AND end_year IS NULL AND NOT ended"));
    }

    [Fact]
    public async Task A_member_is_not_a_credit_of_their_own_band() =>
        Assert.Equal(0L, await Count(BrantBjork, Kyuss, "performer", "true") + await Count(BrantBjork, Kyuss, "writer", "true"));

    [Fact]
    public async Task No_credit_on_a_release_after_the_credited_artist_ended() =>
        Assert.Equal(0L, await Count(Nirvana, FooFighters, "producer", "true"));

    [Fact]
    public async Task Every_fact_carries_source_licence_confidence_and_record_id() =>
        Assert.Equal(0L, await db.ScalarAsync<long>(
            "SELECT count(*) FROM catalog.relation WHERE source = 'Discogs' AND NOT (type = 'credit' AND license = 'CC0-1.0' AND confidence = 0.8 " +
            "AND evidence_rule_id IS NULL AND source_record_id LIKE 'artist/%/artist/%' AND import_run_id IS NOT NULL)"));

    [Fact]
    public async Task Sql_ids_equal_relation_id_for_discogs()
    {
        var expected = RelationId.For(SourceId.Discogs, "artist/83081/producer/artist/56168", RelationType.Credit).Value;

        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM catalog.relation WHERE id = '{expected}'"));
    }

    [Fact]
    public async Task A_second_run_changes_nothing_and_the_data_version_names_the_dump()
    {
        var second = await db.Services.GetRequiredService<DiscogsPipeline>().RunAsync(FixturePath.Discogs, CancellationToken.None);

        Assert.All(second.Counts, c => Assert.Equal((0L, 0L, 0L), (c.Inserted, c.Updated, c.Deleted)));
        Assert.Equal(_first.DataVersion, second.DataVersion);
        Assert.Matches(@"^dc-20261201-[0-9a-f]{16}\.[0-9a-f]{8}\+mb-[0-9a-f]{16}$", second.DataVersion);
    }

    [Fact]
    public async Task The_import_ends_by_vacuuming_and_analysing_the_catalogue_table_it_writes()
    {
        // D-56: twelve million credits land in catalog.relation while the app is in use; routes are planned on its statistics.
        var before = await MusicBrainzPipelineTests.MaintenanceCountsAsync(db);

        await db.Services.GetRequiredService<DiscogsPipeline>().RunAsync(FixturePath.Discogs, CancellationToken.None);

        var after = await MusicBrainzPipelineTests.MaintenanceCountsAsync(db);
        Assert.Equal(["catalog.relation"], DiscogsPipeline.CatalogTables);
        Assert.Equal((1L, 1L), (after["catalog.relation"].Vacuums - before["catalog.relation"].Vacuums,
            after["catalog.relation"].Analyses - before["catalog.relation"].Analyses));
    }

    [Fact]
    public async Task Musicbrainz_reimport_leaves_discogs_relations_alone()
    {
        await db.Services.GetRequiredService<MusicBrainzPipeline>().RunAsync(FixturePath.MusicBrainz, CancellationToken.None);

        Assert.Equal(4L, await db.ScalarAsync<long>("SELECT count(*) FROM catalog.relation WHERE source = 'Discogs'"));
    }

    [Fact]
    public async Task A_file_that_is_not_a_dated_releases_dump_is_refused() =>
        await Assert.ThrowsAsync<ArgumentException>(() =>
            db.Services.GetRequiredService<DiscogsPipeline>().RunAsync(FixturePath.Wikimedia, CancellationToken.None));

    [Fact]
    public async Task Route_expansion_leaves_out_discogs_writer_credits_unless_asked_and_matches_the_domain_rule_d33()
    {
        var graph = new PostgresPathGraph(db.Services.GetRequiredService<NpgsqlDataSource>());
        var credits = new HashSet<RelationType> { RelationType.Credit };
        var melvins = Guid.Parse(Melvins);
        var writer = await db.ScalarAsync<Guid>(
            $"SELECT id FROM catalog.relation WHERE source = 'Discogs' AND from_id = '{Melvins}' AND to_id = '{Nirvana}' AND role = 'writer'");

        var without = await graph.ExpandAsync([melvins], new Traversal(credits, WriterCredits: false), CancellationToken.None);
        var with = await graph.ExpandAsync([melvins], new Traversal(credits, WriterCredits: true), CancellationToken.None);

        Assert.DoesNotContain(without, e => e.Relation == writer);
        Assert.Contains(with, e => e.Relation == writer);
        Assert.Equal(with.Count - 1, without.Count);

        // Parity: over every relation touching the Discogs artists, SQL keeps exactly what Traversal.Allows keeps.
        var nodes = new[] { Kyuss, BrantBjork, Qotsa, Mudhoney, Nirvana, FooFighters, Melvins }.Select(Guid.Parse).ToList();
        foreach (var writers in new[] { false, true })
        {
            var traversal = new Traversal(PathQuery.AllTypes, writers);
            var sql = (await graph.ExpandAsync(nodes, traversal, CancellationToken.None)).Select(e => e.Relation).ToHashSet();
            var relations = await graph.GetRelationsAsync([.. (await graph.ExpandAsync(nodes, new Traversal(PathQuery.AllTypes, true), CancellationToken.None)).Select(e => e.Relation).Distinct()], CancellationToken.None);
            var domain = relations.Where(r => traversal.Allows(r.Type, r.Source, r.Role)).Select(r => r.Id.Value).ToHashSet();
            Assert.Equal(domain.Order(), sql.Order());
        }
    }

    [Fact]
    public async Task Reading_the_dump_is_metered_in_compressed_bytes_of_the_file_and_the_later_stages_have_no_total()
    {
        // Clean-install rehearsal: nine minutes of "import:stage" without a percentage on the full dump.
        var folder = Path.Combine(Path.GetTempPath(), "sonstellation-discogs-meter", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var dump = Path.Combine(folder, "discogs_20261201_releases.xml.gz");
            await using (var target = File.Create(dump))
            await using (var gzip = new System.IO.Compression.GZipStream(target, System.IO.Compression.CompressionLevel.SmallestSize))
            await using (var xml = File.OpenRead(FixturePath.Discogs))
            {
                await xml.CopyToAsync(gzip);
            }

            var length = new FileInfo(dump).Length;
            var readings = new List<ImportReading>();
            var result = await db.Services.GetRequiredService<DiscogsPipeline>()
                .RunAsync(dump, new ImportOptions { Meter = new ImportMeter(readings.Add) }, CancellationToken.None);

            Assert.Equal(ImportRunState.Completed, result.State);
            Assert.True(length < new FileInfo(FixturePath.Discogs).Length, "the fixture should compress, or this test proves nothing about compressed bytes");
            Assert.Equal(new ImportReading(0, length), readings[0]);
            var reading = readings[..^1];
            Assert.All(reading, r => Assert.Equal(length, r.BytesTotal));
            Assert.Equal(reading.Select(r => r.BytesDone).Order(), reading.Select(r => r.BytesDone));
            Assert.Equal(new ImportReading(length, length), reading[^1]); // the whole file was read, so the bar ends at 100 %
            Assert.Equal(new ImportReading(0, null), readings[^1]); // project, apply and finalise: no percentage
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public async Task A_failed_read_of_the_dump_still_ends_the_metered_stage()
    {
        var folder = Path.Combine(Path.GetTempPath(), "sonstellation-discogs-meter", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var dump = Path.Combine(folder, "discogs_20261201_releases.xml.gz");
            await File.WriteAllTextAsync(dump, "not gzip at all");
            var meter = new ImportMeter();

            await Assert.ThrowsAnyAsync<Exception>(() =>
                db.Services.GetRequiredService<DiscogsPipeline>().RunAsync(dump, new ImportOptions { Meter = meter }, CancellationToken.None));

            Assert.Equal(new ImportReading(0, null), meter.Reading);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    private Task<long> Count(string from, string to, string role, string where) =>
        db.ScalarAsync<long>(
            $"SELECT count(*) FROM catalog.relation WHERE source = 'Discogs' AND from_id = '{from}' AND to_id = '{to}' AND role = '{role}' AND {where}");
}
