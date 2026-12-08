using Sonstellation.Application.Ports;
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
        // ADR 0018 (review 4.1, L2): a worker's job lock lives on an open but idle connection for the whole run; a keepalive every 30 s notices
        // a broken one instead of holding a dead session. Set through the builder: the connection string's own values (password) stay as given.
        var settings = new NpgsqlConnectionStringBuilder(connectionString);
        if (settings.KeepAlive == 0) settings.KeepAlive = 30;
        services.AddNpgsqlDataSource(settings.ConnectionString);
        services.AddDbContext<CatalogDbContext>((sp, o) => o.UseNpgsql(sp.GetRequiredService<NpgsqlDataSource>()).UseSnakeCaseNamingConvention());
        // Ingest is the one migrator (ADR 0002): it also applies the admin schema the API writes (FR-110).
        services.AddDbContext<Admin.AdminDbContext>((sp, o) => o
            .UseNpgsql(sp.GetRequiredService<NpgsqlDataSource>(),
                n => n.MigrationsHistoryTable(Admin.AdminDbContext.MigrationsHistoryTable, Admin.AdminDbContext.Schema))
            .UseSnakeCaseNamingConvention());
        // Slice 4.2: the worker reads the admin settings (the Wikimedia contact entered at setup); it never writes them.
        services.AddScoped<IAdminStore, Admin.PostgresAdminStore>();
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
