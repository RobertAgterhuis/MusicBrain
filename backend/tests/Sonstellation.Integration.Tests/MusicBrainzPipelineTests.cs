using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Catalog;
using Sonstellation.Infrastructure.Ingest;
using Sonstellation.Infrastructure.Ingest.MusicBrainz;
using Sonstellation.Infrastructure.Persistence;
using Sonstellation.Infrastructure.Platform;
using Testcontainers.PostgreSql;

namespace Sonstellation.Integration.Tests;

/// <summary>One throwaway PostgreSQL 19 per test class, migrated with the real migrations, plus the ingest services.</summary>
public sealed class CatalogDatabase : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:19.0@sha256:4ea94de574c17f0372722806c949757050fbb1cd7648410fe45d6bba275cc00e").Build();

    public ServiceProvider Services { get; private set; } = null!;

    public string ConnectionString => _postgres.GetConnectionString();

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<IIdGenerator, GuidV7IdGenerator>();
        services.AddSonstellationIngest(_postgres.GetConnectionString());
        Services = services.BuildServiceProvider();
        await using var scope = Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<CatalogDbContext>().Database.MigrateAsync();
    }

    public async Task DisposeAsync()
    {
        await Services.DisposeAsync();
        await _postgres.DisposeAsync();
    }

    public async Task<T> ScalarAsync<T>(string sql)
    {
        await using var connection = new NpgsqlConnection(ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        return (T)(await command.ExecuteScalarAsync())!;
    }
}

/// <summary>ADR 0014 §11: idempotency, determinism, state machine and the mapping, on the real MusicBrainz fixture (D-11).</summary>
[Trait("Category", "Docker")]
public sealed class MusicBrainzPipelineTests(CatalogDatabase db) : IClassFixture<CatalogDatabase>
{
    private const string KingsX = "c8f5272e-8a94-4807-9099-70181e92fc46"; // MusicBrainz: King’s X
    private static readonly string Fixture = Path.Combine(RepoRoot(), "ingest", "fixtures", "musicbrainz", "20261202-002233");

    private MusicBrainzPipeline Pipeline => db.Services.GetRequiredService<MusicBrainzPipeline>();

    // Catalog content hash, excluding the import run id (which differs per run by design).
    private const string CatalogHash = """
        SELECT md5(string_agg(x, '|' ORDER BY x)) FROM (
          SELECT 'a' || row(mbid, kind, name, sort_name, disambiguation, country_code, begin_year, end_year, ended, primary_genre_family,
                            prominence, wikidata_qid)::text AS x FROM catalog.artist
          UNION ALL SELECT 'r' || row(id, type, role, from_id, to_id, begin_year, end_year, ended, source, confidence, evidence_relation_ids)::text FROM catalog.relation
          UNION ALL SELECT 'g' || row(mbid, title, kind, first_year)::text FROM catalog.release_group
          UNION ALL SELECT 'p' || row(artist_mbid, release_group_mbid, position)::text FROM catalog.artist_release_group
          UNION ALL SELECT 'l' || row(subject_id, kind, url)::text FROM catalog.external_link
          UNION ALL SELECT 'n' || row(artist_mbid, genre, family, votes)::text FROM catalog.artist_genre) s
        """;

    [Fact]
    public async Task Second_run_of_the_same_dump_changes_nothing_and_keeps_the_data_version()
    {
        var first = await Pipeline.RunAsync(Fixture, CancellationToken.None);
        var hashAfterFirst = await db.ScalarAsync<string>(CatalogHash);
        var second = await Pipeline.RunAsync(Fixture, CancellationToken.None);

        Assert.Equal(ImportRunState.Completed, first.State);
        // Other tests in this class share the database, so the first run may already find the catalog filled; content is checked instead.
        Assert.True(await db.ScalarAsync<long>("SELECT count(*) FROM catalog.artist") > 400);
        Assert.All(second.Counts, c => Assert.Equal((0L, 0L, 0L), (c.Inserted, c.Updated, c.Deleted)));
        Assert.Equal(first.DataVersion, second.DataVersion);
        Assert.Equal(hashAfterFirst, await db.ScalarAsync<string>(CatalogHash));
    }

    // FR-030, side-project-v2 (user decision 2026-12-05): a derived side project is dated from the first year a shared member had been in
    // both groups, and has no year as soon as one shared member's start is unknown. Recomputed here in C# from the member_of facts.
    [Fact]
    public async Task Side_projects_are_dated_from_the_first_year_a_shared_member_was_in_both_groups()
    {
        await Pipeline.RunAsync(Fixture, CancellationToken.None);

        await using var connection = new NpgsqlConnection(db.ConnectionString);
        await connection.OpenAsync();
        var members = new List<(Guid Person, Guid Group, int? Begin)>();
        await using (var command = new NpgsqlCommand(
            "SELECT r.from_id, r.to_id, r.begin_year FROM catalog.relation r JOIN catalog.artist g ON g.mbid = r.to_id AND g.kind = 'Group' WHERE r.type = 'member_of'",
            connection))
        await using (var reader = await command.ExecuteReaderAsync())
        {
            while (await reader.ReadAsync()) members.Add((reader.GetGuid(0), reader.GetGuid(1), reader.IsDBNull(2) ? null : reader.GetInt16(2)));
        }

        var sides = new List<(Guid From, Guid To, int? Begin, bool Ended, string Version)>();
        await using (var command = new NpgsqlCommand(
            "SELECT from_id, to_id, begin_year, ended, evidence_rule_version FROM catalog.relation WHERE type = 'side_project' AND source = 'Derived'", connection))
        await using (var reader = await command.ExecuteReaderAsync())
        {
            while (await reader.ReadAsync())
            {
                sides.Add((reader.GetGuid(0), reader.GetGuid(1), reader.IsDBNull(2) ? null : reader.GetInt16(2), reader.GetBoolean(3), reader.GetString(4)));
            }
        }

        Assert.NotEmpty(sides);
        Assert.Contains(sides, s => s.Begin is not null);
        Assert.Contains(sides, s => s.Begin is null);
        foreach (var side in sides)
        {
            var pairs = (from a in members.Where(m => m.Group == side.From)
                         from b in members.Where(m => m.Group == side.To && m.Person == a.Person)
                         select a.Begin is { } x && b.Begin is { } y ? Math.Max(x, y) : (int?)null).ToList();
            int? expected = pairs.All(p => p is not null) ? pairs.Min() : null;

            Assert.Equal("v2", side.Version);
            Assert.False(side.Ended);
            Assert.Equal(expected, side.Begin);
        }
    }

    [Fact]
    public async Task Kings_x_has_its_three_members_from_musicbrainz()
    {
        await Pipeline.RunAsync(Fixture, CancellationToken.None);

        var members = await db.ScalarAsync<string>($"""
            SELECT string_agg(a.name, ', ' ORDER BY a.name) FROM catalog.relation r JOIN catalog.artist a ON a.mbid = r.from_id
            WHERE r.to_id = '{KingsX}' AND r.type = 'member_of' AND r.source = 'MusicBrainz'
            """);

        Assert.Contains("Doug Pinnick", members, StringComparison.Ordinal);
        Assert.Contains("Ty Tabor", members, StringComparison.Ordinal);
        Assert.Contains("Jerry Gaskill", members, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Sql_relation_ids_equal_the_domain_RelationId()
    {
        await Pipeline.RunAsync(Fixture, CancellationToken.None);

        await using var connection = new NpgsqlConnection(db.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            "SELECT id, source_record_id, type FROM catalog.relation WHERE source = 'MusicBrainz' ORDER BY id LIMIT 50", connection);
        await using var reader = await command.ExecuteReaderAsync();
        var checkedCount = 0;
        while (await reader.ReadAsync())
        {
            var type = Enum.GetValues<RelationType>().Single(t => t.WireName() == reader.GetString(2));
            Assert.Equal(RelationId.For(SourceId.MusicBrainz, reader.GetString(1), type).Value, reader.GetGuid(0));
            checkedCount++;
        }

        Assert.True(checkedCount > 0);
    }

    [Fact]
    public async Task Derived_relations_carry_rule_version_and_evidence_that_exists()
    {
        await Pipeline.RunAsync(Fixture, CancellationToken.None);

        var orphanEvidence = await db.ScalarAsync<long>("""
            SELECT count(*) FROM catalog.relation d, unnest(d.evidence_relation_ids) e
            WHERE d.source = 'Derived' AND NOT EXISTS (SELECT 1 FROM catalog.relation r WHERE r.id = e AND r.type = 'member_of')
            """);
        var withoutRule = await db.ScalarAsync<long>(
            "SELECT count(*) FROM catalog.relation WHERE source = 'Derived' AND (evidence_rule_version IS NULL OR cardinality(evidence_relation_ids) = 0)");
        var derived = await db.ScalarAsync<long>("SELECT count(*) FROM catalog.relation WHERE source = 'Derived'");

        Assert.True(derived > 0);
        Assert.Equal(0, orphanEvidence);
        Assert.Equal(0, withoutRule);
    }

    [Fact]
    public async Task No_derived_relation_repeats_a_persons_membership()
    {
        // solo-project-v1 (removed 2026-12-04) put a "solo project" edge on the same person-group pair as member_of. Group-group overlaps
        // stay legitimate (a subgroup such as Passengers is a member of U2 and also its side project).
        var duplicates = await db.ScalarAsync<long>("""
            SELECT count(*) FROM catalog.relation d
            JOIN catalog.artist f ON f.mbid = d.from_id JOIN catalog.artist t ON t.mbid = d.to_id
            WHERE d.source = 'Derived' AND 'Person' IN (f.kind, t.kind) AND EXISTS (
                SELECT 1 FROM catalog.relation m WHERE m.type = 'member_of'
                  AND ((m.from_id = d.from_id AND m.to_id = d.to_id) OR (m.from_id = d.to_id AND m.to_id = d.from_id)))
            """);

        Assert.Equal(0L, duplicates);
    }

    [Fact]
    public async Task Discography_positions_run_1_to_n_per_artist_in_discography_order_fr_040()
    {
        await Pipeline.RunAsync(Fixture, CancellationToken.None);

        // Every artist's positions are exactly 1..n (no gaps, no duplicates): the API's page and total rely on it.
        var broken = await db.ScalarAsync<long>("""
            SELECT count(*) FROM (SELECT artist_mbid FROM catalog.artist_release_group GROUP BY artist_mbid
                                  HAVING min(position) <> 1 OR max(position) <> count(*) OR count(DISTINCT position) <> count(*)) x
            """);
        Assert.Equal(0L, broken);

        // discography-order-v1: no release of a later kind before one of an earlier kind, and within a kind never an earlier year after a later.
        var outOfOrder = await db.ScalarAsync<long>("""
            SELECT count(*) FROM (
              SELECT array_position(ARRAY['Album','Ep','SingleRelease','Broadcast','Other'], g.kind) AS k, coalesce(g.first_year, 32767) AS y,
                     lag(array_position(ARRAY['Album','Ep','SingleRelease','Broadcast','Other'], g.kind)) OVER w AS pk,
                     lag(coalesce(g.first_year, 32767)) OVER w AS py
              FROM catalog.artist_release_group a JOIN catalog.release_group g ON g.mbid = a.release_group_mbid
              WINDOW w AS (PARTITION BY a.artist_mbid ORDER BY a.position)) s
            WHERE k < pk OR (k = pk AND y < py)
            """);
        Assert.Equal(0L, outOfOrder);
        Assert.True(await db.ScalarAsync<long>($"SELECT count(*) FROM catalog.artist_release_group WHERE artist_mbid = '{KingsX}'") > 10);
    }

    [Fact]
    public async Task A_broken_dump_fails_the_run_records_it_and_releases_the_lock()
    {
        var broken = Path.Combine(Path.GetTempPath(), "sonst-broken-" + Guid.NewGuid().ToString("N"));
        CopyDirectory(Fixture, broken);
        await File.WriteAllTextAsync(Path.Combine(broken, "mbdump", "artist_type"), "1\tPerson\n");

        await Assert.ThrowsAsync<InvalidDataException>(() => Pipeline.RunAsync(broken, CancellationToken.None));
        var lastState = await db.ScalarAsync<string>("SELECT state FROM ingest.import_run ORDER BY requested_at DESC LIMIT 1");
        var transitions = await db.ScalarAsync<string>("""
            SELECT string_agg(from_state || '>' || to_state, ',' ORDER BY id) FROM ingest.import_run_transition
            WHERE import_run_id = (SELECT id FROM ingest.import_run ORDER BY requested_at DESC LIMIT 1)
            """);
        var next = await Pipeline.RunAsync(Fixture, CancellationToken.None);

        Assert.Equal("Failed", lastState);
        Assert.Equal("Requested>Processing,Processing>Failed", transitions);
        Assert.Equal(ImportRunState.Completed, next.State);
        Directory.Delete(broken, recursive: true);
    }

    // Review 4.1, M2: a dump that would delete more than 5 % of the relations rolls back whole unless an administrator allowed it.
    [Fact]
    public async Task A_dump_that_deletes_more_than_five_percent_is_rolled_back_unless_allowed()
    {
        await Pipeline.RunAsync(Fixture, CancellationToken.None);
        var before = await db.ScalarAsync<string>(CatalogHash);
        var shrunk = Path.Combine(Path.GetTempPath(), "sonst-shrunk-" + Guid.NewGuid().ToString("N"));
        CopyDirectory(Fixture, shrunk);
        try
        {
            var relations = Path.Combine(shrunk, "mbdump", "l_artist_artist");
            var lines = await File.ReadAllLinesAsync(relations);
            await File.WriteAllLinesAsync(relations, lines.Take(lines.Length / 2));

            var refused = await Assert.ThrowsAsync<LargeDeleteRefusedException>(() => Pipeline.RunAsync(shrunk, CancellationToken.None));
            Assert.Equal("catalog.relation", refused.Table);
            Assert.True(refused.Deleted * 100 > refused.RowsBefore * 5);
            Assert.Equal(before, await db.ScalarAsync<string>(CatalogHash)); // nothing applied
            Assert.Equal("Failed", await db.ScalarAsync<string>("SELECT state FROM ingest.import_run ORDER BY requested_at DESC LIMIT 1"));

            var allowed = await Pipeline.RunAsync(shrunk, new ImportOptions(AllowLargeDelete: true), CancellationToken.None);
            Assert.Equal(ImportRunState.Completed, allowed.State);
            Assert.NotEqual(before, await db.ScalarAsync<string>(CatalogHash));
        }
        finally
        {
            Directory.Delete(shrunk, recursive: true);
            await Pipeline.RunAsync(Fixture, new ImportOptions(AllowLargeDelete: true), CancellationToken.None); // restore for the other tests
        }

        Assert.Equal(before, await db.ScalarAsync<string>(CatalogHash));
    }

    // Security review of 4.1: the guard counts per source. With Discogs credits the relation table is mostly other sources' rows, so half of
    // MusicBrainz's own relations is far below 5 % of the whole table — it must still be refused.
    [Fact]
    public async Task The_guard_counts_one_sources_relations_not_the_whole_table()
    {
        await Pipeline.RunAsync(Fixture, CancellationToken.None);
        await ExecuteSqlAsync("""
            INSERT INTO catalog.relation (id, type, role, from_kind, from_id, to_kind, to_id, begin_year, begin_month, begin_day, end_year,
                end_month, end_day, ended, source, source_record_id, license, confidence, evidence_rule_id, evidence_rule_version,
                evidence_relation_ids, import_run_id)
            SELECT gen_random_uuid(), type, role, from_kind, from_id, to_kind, to_id, begin_year, begin_month, begin_day, end_year, end_month,
                end_day, ended, 'Discogs', source_record_id || '-pad-' || g, license, confidence, evidence_rule_id, evidence_rule_version,
                evidence_relation_ids, import_run_id
            FROM catalog.relation, generate_series(1, 200) AS g WHERE source = 'MusicBrainz'
            """);
        var before = await db.ScalarAsync<string>(CatalogHash);
        var shrunk = Path.Combine(Path.GetTempPath(), "sonst-shrunk-" + Guid.NewGuid().ToString("N"));
        CopyDirectory(Fixture, shrunk);
        try
        {
            var relations = Path.Combine(shrunk, "mbdump", "l_artist_artist");
            var lines = await File.ReadAllLinesAsync(relations);
            await File.WriteAllLinesAsync(relations, lines.Take(lines.Length / 2));

            var refused = await Assert.ThrowsAsync<LargeDeleteRefusedException>(() => Pipeline.RunAsync(shrunk, CancellationToken.None));
            Assert.Equal("catalog.relation", refused.Table);
            Assert.Equal(before, await db.ScalarAsync<string>(CatalogHash));
        }
        finally
        {
            Directory.Delete(shrunk, recursive: true);
            await ExecuteSqlAsync("DELETE FROM catalog.relation WHERE source = 'Discogs' AND source_record_id LIKE '%-pad-%'");
            await Pipeline.RunAsync(Fixture, new ImportOptions(AllowLargeDelete: true), CancellationToken.None);
        }
    }

    [Theory]
    [InlineData("artist")]
    [InlineData("l_artist_artist")]
    public async Task An_empty_core_table_is_refused_before_anything_is_applied(string table)
    {
        await Pipeline.RunAsync(Fixture, CancellationToken.None);
        var before = await db.ScalarAsync<string>(CatalogHash);
        var emptied = Path.Combine(Path.GetTempPath(), "sonst-empty-" + Guid.NewGuid().ToString("N"));
        CopyDirectory(Fixture, emptied);
        try
        {
            await File.WriteAllTextAsync(Path.Combine(emptied, "mbdump", table), "");

            var refused = await Assert.ThrowsAsync<InvalidDataException>(() =>
                Pipeline.RunAsync(emptied, new ImportOptions(AllowLargeDelete: true), CancellationToken.None));

            Assert.Contains(table, refused.Message, StringComparison.Ordinal);
            Assert.Equal(before, await db.ScalarAsync<string>(CatalogHash));
        }
        finally
        {
            Directory.Delete(emptied, recursive: true);
        }
    }

    [Fact]
    public async Task Copying_the_table_files_is_metered_in_bytes_of_those_files_and_the_later_stages_have_no_total()
    {
        // Clean-install rehearsal: the import showed only a changing raw step id; the long first stage reads files, so it has a percentage.
        var readings = new List<ImportReading>();

        var result = await Pipeline.RunAsync(Fixture, new ImportOptions { Meter = new ImportMeter(readings.Add) }, CancellationToken.None);

        Assert.Equal(ImportRunState.Completed, result.State);
        var staged = (await TablesAsync("mb_raw")).Sum(t => new FileInfo(Path.Combine(Fixture, "mbdump", t)).Length);
        Assert.True(staged > 0);
        Assert.Equal(new ImportReading(0, staged), readings[0]);
        var reading = readings[..^1];
        Assert.All(reading, r => Assert.Equal(staged, r.BytesTotal));
        Assert.Equal(reading.Select(r => r.BytesDone).Order(), reading.Select(r => r.BytesDone));
        Assert.True(reading.Select(r => r.BytesDone).Distinct().Count() > 10, "one step per table file at least");
        Assert.Equal(new ImportReading(staged, staged), reading[^1]); // every byte of every table file, so the bar ends at 100 %
        Assert.Equal(new ImportReading(0, null), readings[^1]); // prepare, project, derive, apply, finalise: no percentage
    }

    [Fact]
    public async Task The_import_ends_by_vacuuming_and_analysing_every_catalogue_table_it_writes()
    {
        // D-56: setup may finish as soon as this import completed, long before the closing maintenance. Without statistics the planner
        // guesses on three million new rows, and without a visibility map every index-only read fetches the row as well.
        var before = await MaintenanceCountsAsync(db);

        await Pipeline.RunAsync(Fixture, CancellationToken.None);

        var after = await MaintenanceCountsAsync(db);
        Assert.Equal(MusicBrainzPipeline.CatalogTables.Order(), ["catalog.artist", "catalog.artist_genre", "catalog.artist_release_group",
            "catalog.artist_search_term", "catalog.external_link", "catalog.relation", "catalog.release_group"]);
        Assert.All(MusicBrainzPipeline.CatalogTables, table => Assert.Equal((table, 1L, 1L),
            (table, after[table].Vacuums - before[table].Vacuums, after[table].Analyses - before[table].Analyses)));
        Assert.All(MusicBrainzPipeline.CatalogTables, table => Assert.True(after[table].Tuples >= 0, $"{table} has no planner statistics"));
    }

    /// <summary>Per catalogue table: the manual VACUUMs and ANALYZEs so far (autovacuum counts apart) and the planner's row estimate (−1: never analysed).</summary>
    internal static async Task<Dictionary<string, (long Vacuums, long Analyses, float Tuples)>> MaintenanceCountsAsync(CatalogDatabase db)
    {
        await using var connection = new NpgsqlConnection(db.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand("""
            SELECT s.schemaname || '.' || s.relname, s.vacuum_count, s.analyze_count, c.reltuples
            FROM pg_stat_user_tables s JOIN pg_class c ON c.oid = s.relid WHERE s.schemaname = 'catalog'
            """, connection);
        await using var reader = await command.ExecuteReaderAsync();
        var counts = new Dictionary<string, (long, long, float)>(StringComparer.Ordinal);
        while (await reader.ReadAsync()) counts[reader.GetString(0)] = (reader.GetInt64(1), reader.GetInt64(2), reader.GetFloat(3));
        return counts;
    }

    private async Task<List<string>> TablesAsync(string schema)
    {
        await using var connection = new NpgsqlConnection(db.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand("SELECT table_name FROM information_schema.tables WHERE table_schema = @s", connection);
        command.Parameters.AddWithValue("s", schema);
        await using var reader = await command.ExecuteReaderAsync();
        var tables = new List<string>();
        while (await reader.ReadAsync()) tables.Add(reader.GetString(0));
        return tables;
    }

    private async Task ExecuteSqlAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(db.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    private static void CopyDirectory(string from, string to)
    {
        foreach (var dir in Directory.GetDirectories(from, "*", SearchOption.AllDirectories)) Directory.CreateDirectory(dir.Replace(from, to, StringComparison.Ordinal));
        Directory.CreateDirectory(to);
        foreach (var file in Directory.GetFiles(from, "*", SearchOption.AllDirectories)) File.Copy(file, file.Replace(from, to, StringComparison.Ordinal));
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "global.json"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Repository root (global.json) not found.");
    }
}
