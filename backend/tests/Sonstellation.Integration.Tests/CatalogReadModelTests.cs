using Sonstellation.Domain.Paths;
using Sonstellation.Domain.Exploration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Catalog;
using Sonstellation.Domain.Common;
using Sonstellation.Infrastructure.Catalog;
using Sonstellation.Infrastructure.Ingest.MusicBrainz;

namespace Sonstellation.Integration.Tests;

/// <summary>Catalog read adapters on the real fixture: line-up (FR-031, used by the Phase 2 line-up view) and licence-code mapping (R-05).</summary>
[Trait("Category", "Docker")]
public sealed class CatalogReadModelTests(CatalogDatabase db) : IClassFixture<CatalogDatabase>, IAsyncLifetime
{
    private static readonly Mbid KingsX = new(Guid.Parse("c8f5272e-8a94-4807-9099-70181e92fc46"));

    private PostgresGraphReadModel Graph => new(db.Services.GetRequiredService<NpgsqlDataSource>());

    private PostgresPathGraph PathGraph => new(db.Services.GetRequiredService<NpgsqlDataSource>());

    public async Task InitializeAsync() =>
        await db.Services.GetRequiredService<MusicBrainzPipeline>().RunAsync(FixturePath.MusicBrainz, CancellationToken.None);

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task The_lineup_of_kings_x_is_its_three_members_in_a_stable_order()
    {
        var first = await Graph.GetLineupAsync(KingsX, CancellationToken.None);
        var second = await Graph.GetLineupAsync(KingsX, CancellationToken.None);

        Assert.Equal(3, first.Count);
        var relations = first.SelectMany(m => m.Memberships).ToList();
        Assert.All(relations, r => Assert.Equal(RelationType.MemberOf, r.Type));
        Assert.All(relations, r => Assert.Equal(KingsX.Value, r.To.Id));
        Assert.All(first, m => Assert.All(m.Memberships, r => Assert.Equal(m.Member.Id.Value, r.From.Id)));
        Assert.Equal(first.Select(m => m.Member.Id), second.Select(m => m.Member.Id));

        // lineup-order-v1: King's X has no dated memberships (RK-17), so the order falls back to the name.
        Assert.Equal(first.Select(m => m.Member.Name).Order(StringComparer.OrdinalIgnoreCase), first.Select(m => m.Member.Name));
    }

    // FR-030: the SQL filter keeps exactly what Period.StatusIn does not call inactive (time-filter-v1 has one rule, two spellings).
    [Theory]
    [InlineData(null, null, false)]
    [InlineData(1980, null, false)]
    [InlineData(1995, null, false)]
    [InlineData(1980, 1993, true)]
    [InlineData(1980, 1994, true)]
    [InlineData(1980, null, true)]
    [InlineData(null, 1993, true)]
    [InlineData(null, 1995, true)]
    [InlineData(1994, 1994, true)]
    public async Task The_sql_time_filter_matches_the_domain_rule(int? begin, int? end, bool ended)
    {
        var dataSource = db.Services.GetRequiredService<NpgsqlDataSource>();
        foreach (var year in new[] { 1979, 1980, 1993, 1994, 1995, 2030 })
        {
            await using var command = dataSource.CreateCommand(
                $"SELECT {PostgresGraphReadModel.NotInactive} FROM (SELECT @b::smallint AS begin_year, @e::smallint AS end_year, @ended AS ended) r");
            command.Parameters.AddWithValue("b", begin is null ? DBNull.Value : (short)begin.Value);
            command.Parameters.AddWithValue("e", end is null ? DBNull.Value : (short)end.Value);
            command.Parameters.AddWithValue("ended", ended);
            command.Parameters.Add(new NpgsqlParameter("at", NpgsqlTypes.NpgsqlDbType.Smallint) { Value = (short)year });
            var kept = (bool)(await command.ExecuteScalarAsync())!;

            var period = new Period(begin is null ? null : new PartialDate(begin.Value), end is null ? null : new PartialDate(end.Value), ended);
            Assert.Equal(period.StatusIn(year) != TimeStatus.Inactive, kept);
        }
    }

    // FR-021: the SQL neighbour filter keeps exactly what NeighbourFilter.Keeps keeps (neighbour-filter-v1, two spellings of one rule).
    [Theory]
    [InlineData("Metal", "US", 1970, null)]
    [InlineData("Rock", "US", 1970, null)]
    [InlineData(null, "US", 1970, null)]
    [InlineData("Metal", "GB", 1970, null)]
    [InlineData("Metal", null, 1970, null)]
    [InlineData("Metal", "US", 1990, null)]
    [InlineData("Metal", "US", 1940, 1959)]
    [InlineData("Metal", "US", 1940, 1960)]
    [InlineData("Metal", "US", null, null)]
    [InlineData("Metal", "US", null, 1959)]
    public async Task The_sql_neighbour_filter_matches_the_domain_rule(string? family, string? country, int? begin, int? end)
    {
        var dataSource = db.Services.GetRequiredService<NpgsqlDataSource>();
        var artist = new Artist(new Mbid(Guid.NewGuid()), ArtistKind.Group, "X", "X", null, country,
            new Period(begin is null ? null : new PartialDate(begin.Value), end is null ? null : new PartialDate(end.Value), end is not null), [],
            family is null ? null : Enum.Parse<GenreFamily>(family), new Prominence(0.5, "test"), new ExternalIdentifiers(null, null));
        NeighbourFilter[] filters =
        [
            NeighbourFilter.None,
            new(new HashSet<GenreFamily> { GenreFamily.Metal }, new HashSet<string>(StringComparer.Ordinal), null),
            new(new HashSet<GenreFamily>(), new HashSet<string>(["US", "CA"], StringComparer.Ordinal), null),
            new(new HashSet<GenreFamily>(), new HashSet<string>(StringComparer.Ordinal), new Era(1960, 1979)),
            new(new HashSet<GenreFamily> { GenreFamily.Metal, GenreFamily.Punk }, new HashSet<string>(["US"], StringComparer.Ordinal), new Era(1960, 1979)),
        ];

        foreach (var filter in filters)
        {
            await using var command = dataSource.CreateCommand(
                $"SELECT {PostgresGraphReadModel.KeepsNeighbour} FROM (SELECT @f::text AS primary_genre_family, @c::text AS country_code, @b::smallint AS begin_year, @e::smallint AS end_year) a");
            command.Parameters.AddWithValue("f", family is null ? DBNull.Value : family);
            command.Parameters.AddWithValue("c", country is null ? DBNull.Value : country);
            command.Parameters.AddWithValue("b", begin is null ? DBNull.Value : (short)begin.Value);
            command.Parameters.AddWithValue("e", end is null ? DBNull.Value : (short)end.Value);
            command.Parameters.Add(new NpgsqlParameter("families", NpgsqlTypes.NpgsqlDbType.Array | NpgsqlTypes.NpgsqlDbType.Text)
            {
                Value = filter.GenreFamilies.Count == 0 ? DBNull.Value : filter.GenreFamilies.Select(x => x.ToString()).ToArray(),
            });
            command.Parameters.Add(new NpgsqlParameter("countries", NpgsqlTypes.NpgsqlDbType.Array | NpgsqlTypes.NpgsqlDbType.Text)
            {
                Value = filter.Countries.Count == 0 ? DBNull.Value : filter.Countries.ToArray(),
            });
            command.Parameters.Add(new NpgsqlParameter("era_from", NpgsqlTypes.NpgsqlDbType.Smallint) { Value = filter.Era is { } a ? (short)a.From : DBNull.Value });
            command.Parameters.Add(new NpgsqlParameter("era_to", NpgsqlTypes.NpgsqlDbType.Smallint) { Value = filter.Era is { } z ? (short)z.To : DBNull.Value });

            Assert.Equal(filter.Keeps(artist), (bool)(await command.ExecuteScalarAsync())!);
        }
    }

    [Fact]
    public async Task A_dated_lineup_starts_with_the_founders_and_keeps_each_members_periods_in_order()
    {
        var lineup = await Graph.GetLineupAsync(new Mbid(Guid.Parse("28503ab7-8bf2-4666-a7bd-2644bfc7cb1d")), CancellationToken.None);

        var starts = lineup.Select(m => m.Memberships.Min(r => r.Period.Begin?.Year ?? int.MaxValue)).ToList();
        Assert.Equal(starts.Order(), starts);
        Assert.All(lineup, m => Assert.Equal(m.Memberships.Select(r => r.Period.Begin?.Year ?? int.MaxValue).Order(), m.Memberships.Select(r => r.Period.Begin?.Year ?? int.MaxValue)));
        Assert.Equal(lineup.Count, lineup.Select(m => m.Member.Id).Distinct().Count());
    }

    [Fact]
    public async Task A_group_without_members_has_an_empty_lineup() =>
        Assert.Empty(await Graph.GetLineupAsync(new Mbid(Guid.Parse("00000000-0000-4000-8000-000000000000")), CancellationToken.None));

    [Theory]
    [InlineData("CC0-1.0", LicenseId.Cc0)]
    [InlineData("CC-BY-SA-4.0", LicenseId.CcBySa40)]
    [InlineData("CC-BY-NC-SA-3.0", LicenseId.CcByNcSa30)]
    [InlineData("proprietary-terms", LicenseId.ProprietaryTerms)]
    public void Known_licence_codes_map_to_their_licence(string code, LicenseId expected) => Assert.Equal(expected, CatalogMapping.License(code));

    [Fact]
    public void An_unknown_licence_code_fails_loudly_instead_of_defaulting() =>
        Assert.Throws<InvalidDataException>(() => CatalogMapping.License("CC-BY-4.0"));

    private static readonly Traversal MembersOnly = new(new HashSet<RelationType> { RelationType.MemberOf }, WriterCredits: false);

    [Fact]
    public async Task Path_expansion_walks_relations_in_both_directions_fr_050()
    {
        // The members point at King's X ("member of"): expanding King's X reaches them against the stored direction.
        var members = (await Graph.GetLineupAsync(KingsX, CancellationToken.None)).SelectMany(m => m.Memberships).ToList();
        var edges = await PathGraph.ExpandAsync([KingsX.Value], MembersOnly, CancellationToken.None);

        Assert.All(edges, e => Assert.Equal(KingsX.Value, e.Node));
        Assert.Equal(members.Select(m => m.From.Id).Order(), edges.Select(e => e.Other).Order());

        var back = await PathGraph.ExpandAsync([members[0].From.Id], MembersOnly, CancellationToken.None);
        Assert.Contains(back, e => e.Other == KingsX.Value && e.Relation == members[0].Id.Value);
    }

    [Fact]
    public async Task Bounded_expansion_returns_at_most_the_asked_rows_fr_060()
    {
        var types = MembersOnly;
        var all = await PathGraph.ExpandAsync([KingsX.Value], types, CancellationToken.None);
        Assert.True(all.Count > 2);

        Assert.Equal(2, (await PathGraph.ExpandBoundedAsync([KingsX.Value], types, 2, CancellationToken.None)).Count);
        Assert.Equal(all.OrderBy(e => e.Relation), (await PathGraph.ExpandBoundedAsync([KingsX.Value], types, all.Count + 1, CancellationToken.None)).OrderBy(e => e.Relation));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => PathGraph.ExpandBoundedAsync([KingsX.Value], types, 0, CancellationToken.None));
    }

    [Fact]
    public async Task Prominence_is_read_for_known_artists_only_fr_060()
    {
        var scores = await PathGraph.GetProminenceAsync([KingsX.Value, Guid.Empty], CancellationToken.None);

        Assert.Equal([KingsX.Value], scores.Keys);
        Assert.InRange(scores[KingsX.Value], 0.0, 1.0);
    }

    [Fact]
    public async Task Path_expansion_refuses_more_than_one_batch() =>
        await Assert.ThrowsAsync<ArgumentException>(() => PathGraph.ExpandAsync(
            [.. Enumerable.Range(0, IPathGraph.MaxBatch + 1).Select(_ => Guid.NewGuid())], new Traversal(PathQueryTypes.All, WriterCredits: false), CancellationToken.None));

    [Fact]
    public async Task Path_records_load_by_id()
    {
        var members = (await Graph.GetLineupAsync(KingsX, CancellationToken.None)).SelectMany(m => m.Memberships).ToList();
        var relations = await PathGraph.GetRelationsAsync([members[0].Id.Value], CancellationToken.None);
        var artists = await PathGraph.GetArtistsAsync([KingsX.Value, KingsX.Value], CancellationToken.None);

        Assert.Equal(members[0].Id, Assert.Single(relations).Id);
        Assert.Equal(KingsX, Assert.Single(artists).Id);
    }

    private static class PathQueryTypes
    {
        public static readonly IReadOnlySet<RelationType> All = Sonstellation.Domain.Paths.PathQuery.AllTypes;
    }
}
