using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Sonstellation.Infrastructure.Ingest.MusicBrainz;

namespace Sonstellation.Integration.Tests;

/// <summary>The real API on a throwaway Postgres (Testcontainers) with the MusicBrainz fixture imported.</summary>
public sealed class ApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public CatalogDatabase Database { get; } = new();

    public async Task InitializeAsync()
    {
        await Database.InitializeAsync();
        await Database.Services.GetRequiredService<MusicBrainzPipeline>().RunAsync(FixturePath.MusicBrainz, CancellationToken.None);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder) =>
        builder.UseSetting("ConnectionStrings:Sonstellation", Database.ConnectionString);

    async Task IAsyncLifetime.DisposeAsync()
    {
        await base.DisposeAsync();
        await Database.DisposeAsync();
    }
}
