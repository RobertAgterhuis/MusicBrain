using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Npgsql;
using Sonstellation.Application.Exploration;
using Sonstellation.Application.Ports;

namespace Sonstellation.Infrastructure.Catalog;

public static class CatalogServiceCollectionExtensions
{
    /// <summary>Read side of the catalog for the API (ADR 0002). The API role only needs SELECT on schema catalog.</summary>
    public static IServiceCollection AddSonstellationCatalogReads(this IServiceCollection services, string connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        services.AddNpgsqlDataSource(connectionString);
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<PostgresGraphReadModel>(sp => new(sp.GetRequiredService<NpgsqlDataSource>(), sp.GetRequiredService<CatalogDataVersion>()));
        services.AddSingleton<IGraphReadModel>(sp => sp.GetRequiredService<PostgresGraphReadModel>());
        // The raw read for the version cache: a second, uncached model so the cache never asks itself.
        services.AddSingleton<CatalogDataVersion>(sp => new(new PostgresGraphReadModel(sp.GetRequiredService<NpgsqlDataSource>()), sp.GetRequiredService<TimeProvider>()));
        services.AddSingleton<IArtistSearch, PostgresArtistSearch>();
        services.AddSingleton<PostgresArtistDetails>();
        services.AddSingleton<IArtistDetails>(sp => sp.GetRequiredService<PostgresArtistDetails>());
        services.AddSingleton<IArtistLinks>(sp => sp.GetRequiredService<PostgresArtistDetails>());
        services.AddSingleton<IPathGraph, PostgresPathGraph>();
        services.AddSingleton<ICatalogLookup, PostgresCatalogLookup>();
        services.AddSingleton<ICatalogStatistics, PostgresCatalogStatistics>();
        services.AddSingleton<ICatalogStatistics, PostgresCatalogStatistics>();
        services.AddSingleton(new QueryOptions());
        services.AddSingleton<IQueryExecutor, PostgresQueryExecutor>();
        services.AddHealthChecks().AddCheck<CatalogHealthCheck>("catalog", tags: ["ready"]);
        return services;
    }
}

/// <summary>NFR-04 readiness: the catalog answers and has a data version (an empty catalog is not ready to serve).</summary>
internal sealed class CatalogHealthCheck(NpgsqlDataSource dataSource) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            await using var command = dataSource.CreateCommand("SELECT value FROM catalog.data_version WHERE id = 1");
            return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is string version
                ? HealthCheckResult.Healthy($"data version {version}")
                : HealthCheckResult.Unhealthy("Catalog has no data version yet (no completed import).");
        }
        catch (NpgsqlException ex)
        {
            return HealthCheckResult.Unhealthy("Catalog database unreachable.", ex);
        }
    }
}
