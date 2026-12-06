using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Sonstellation.Infrastructure.Ingest.MusicBrainz;
using Sonstellation.Infrastructure.Persistence;
using Sonstellation.Infrastructure.Ops;
using Sonstellation.Infrastructure.Personal;

namespace Sonstellation.Infrastructure.Ingest;

public static class IngestServiceCollectionExtensions
{
    /// <summary>Ingest services (ADR 0014). The connection string comes from the environment (ConnectionStrings__Sonstellation, ADR 0009).</summary>
    public static IServiceCollection AddSonstellationIngest(this IServiceCollection services, string connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        services.AddNpgsqlDataSource(connectionString);
        services.AddDbContext<CatalogDbContext>((sp, o) => o.UseNpgsql(sp.GetRequiredService<NpgsqlDataSource>()).UseSnakeCaseNamingConvention());
        // Ingest is the one migrator (ADR 0002): it also applies the admin schema the API writes (FR-110).
        services.AddDbContext<Admin.AdminDbContext>((sp, o) => o
            .UseNpgsql(sp.GetRequiredService<NpgsqlDataSource>(),
                n => n.MigrationsHistoryTable(Admin.AdminDbContext.MigrationsHistoryTable, Admin.AdminDbContext.Schema))
            .UseSnakeCaseNamingConvention());
        services.AddPersonalDbContext();
        // ADR 0018: the worker's job queue in schema ops (applied by migrate; used by the worker host).
        services.AddSonstellationOps();
        services.AddScoped<ImportRunLog>();
        services.AddSingleton<ImportRunLogFactory>();
        services.AddSingleton<MusicBrainzPipeline>();
        services.AddSingleton<Wikimedia.WikimediaPipeline>();
        services.AddSingleton<Discogs.DiscogsPipeline>();
        return services;
    }
}
