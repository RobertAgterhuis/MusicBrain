using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Sonstellation.Infrastructure.Ingest.MusicBrainz;
using Sonstellation.Infrastructure.Persistence;

namespace Sonstellation.Infrastructure.Ingest;

public static class IngestServiceCollectionExtensions
{
    /// <summary>Ingest services (ADR 0014). The connection string comes from the environment (ConnectionStrings__Sonstellation, ADR 0009).</summary>
    public static IServiceCollection AddSonstellationIngest(this IServiceCollection services, string connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        services.AddNpgsqlDataSource(connectionString);
        services.AddDbContext<CatalogDbContext>((sp, o) => o.UseNpgsql(sp.GetRequiredService<NpgsqlDataSource>()).UseSnakeCaseNamingConvention());
        services.AddScoped<ImportRunLog>();
        services.AddSingleton<ImportRunLogFactory>();
        services.AddSingleton<MusicBrainzPipeline>();
        services.AddSingleton<Wikimedia.WikimediaPipeline>();
        return services;
    }
}
