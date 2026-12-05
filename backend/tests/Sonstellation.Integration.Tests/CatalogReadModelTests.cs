using Microsoft.Extensions.DependencyInjection;
using Npgsql;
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

    public async Task InitializeAsync() =>
        await db.Services.GetRequiredService<MusicBrainzPipeline>().RunAsync(FixturePath.MusicBrainz, CancellationToken.None);

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task The_lineup_of_kings_x_is_its_three_members_in_a_stable_order()
    {
        var first = await Graph.GetLineupAsync(KingsX, CancellationToken.None);
        var second = await Graph.GetLineupAsync(KingsX, CancellationToken.None);

        Assert.Equal(3, first.Count);
        Assert.All(first, r => Assert.Equal(RelationType.MemberOf, r.Type));
        Assert.All(first, r => Assert.Equal(KingsX.Value, r.To.Id));
        Assert.Equal(first.Select(r => r.Id), second.Select(r => r.Id));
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
}
