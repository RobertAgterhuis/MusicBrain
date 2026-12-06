using Microsoft.EntityFrameworkCore;
using Sonstellation.Application.Ports;
using Sonstellation.Infrastructure.Ingest;
using Sonstellation.Infrastructure.Ingest.Discogs;
using Sonstellation.Infrastructure.Ingest.MusicBrainz;
using Sonstellation.Infrastructure.Ingest.Wikimedia;
using Npgsql;
using Sonstellation.Infrastructure.Observability;
using Sonstellation.Infrastructure.Persistence;
using Sonstellation.Infrastructure.Platform;

// Ingest host (ADR 0014). Phase 1: one-shot runs from the command line.
//   dotnet run --project src/Sonstellation.Ingest -- migrate
//   dotnet run --project src/Sonstellation.Ingest -- musicbrainz <extracted-dump-dir>
//   dotnet run --project src/Sonstellation.Ingest -- wikimedia-fetch <snapshot-dir> [--top N]   (network; needs Wikimedia__UserAgent)
//   dotnet run --project src/Sonstellation.Ingest -- wikimedia <snapshot-dir>                    (after a MusicBrainz import)
//   dotnet run --project src/Sonstellation.Ingest -- discogs <discogs_YYYYMMDD_releases.xml.gz>  (after a MusicBrainz import)
// Scheduled runs (Quartz.NET) follow when replication packets are added; until then a dump import is an explicit act.
var builder = Host.CreateApplicationBuilder(args);
var connectionString = builder.Configuration.GetConnectionString("Sonstellation")
    ?? throw new InvalidOperationException("Set ConnectionStrings__Sonstellation in the environment (ADR 0009).");

builder.Services.AddSonstellationObservability(builder.Configuration, "sonstellation-ingest");
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<IIdGenerator, GuidV7IdGenerator>();
builder.Services.AddSonstellationIngest(connectionString);

using var host = builder.Build();
var command = args.FirstOrDefault(a => !a.StartsWith('-')) ?? "help";

await using (var scope = host.Services.CreateAsyncScope())
{
    // Ingest owns the catalog schema (ADR 0002): it applies pending migrations before anything else.
    // Migrations may backfill millions of rows on the full dump (D-11), far beyond the 30 s default command timeout.
    var catalog = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();
    catalog.Database.SetCommandTimeout(TimeSpan.FromMinutes(30));
    await catalog.Database.MigrateAsync();
    await scope.ServiceProvider.GetRequiredService<Sonstellation.Infrastructure.Admin.AdminDbContext>().Database.MigrateAsync();
    await scope.ServiceProvider.GetRequiredService<Sonstellation.Infrastructure.Personal.PersonalDbContext>().Database.MigrateAsync();
}

switch (command)
{
    case "migrate":
        Console.WriteLine("Catalog, admin and personal schemas are up to date.");
        return 0;
    case "musicbrainz" when args.Length >= 2:
        Print(await host.Services.GetRequiredService<MusicBrainzPipeline>().RunAsync(args[1], CancellationToken.None));
        return 0;
    case "wikimedia" when args.Length >= 2:
        Print(await host.Services.GetRequiredService<WikimediaPipeline>().RunAsync(args[1], CancellationToken.None));
        return 0;
    case "discogs" when args.Length >= 2:
        Print(await host.Services.GetRequiredService<DiscogsPipeline>().RunAsync(args[1], CancellationToken.None));
        return 0;
    case "wikimedia-fetch" when args.Length >= 2:
        {
            var top = args.SkipWhile(a => a != "--top").Skip(1).Select(int.Parse).FirstOrDefault(2000);
            var options = WikimediaFetchOptions.Create(builder.Configuration["Wikimedia:UserAgent"]);
            var qids = new List<string>();
            await using (var query = host.Services.GetRequiredService<NpgsqlDataSource>().CreateCommand(
                "SELECT wikidata_qid FROM catalog.artist WHERE wikidata_qid IS NOT NULL ORDER BY prominence DESC, mbid LIMIT @top"))
            {
                query.Parameters.AddWithValue("top", top);
                await using var reader = await query.ExecuteReaderAsync();
                while (await reader.ReadAsync()) qids.Add(reader.GetString(0));
            }

            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(90) };
            var fetcher = new WikimediaFetcher(http, options, TimeProvider.System, host.Services.GetRequiredService<ILogger<WikimediaFetcher>>());
            Console.WriteLine($"Snapshot {await fetcher.FetchAsync(qids, args[1], CancellationToken.None)} written to {args[1]} ({qids.Count} artists).");
            return 0;
        }

    default:
        Console.WriteLine("Usage: Sonstellation.Ingest migrate | musicbrainz <extracted-dump-dir> | wikimedia-fetch <snapshot-dir> [--top N] | wikimedia <snapshot-dir> | discogs <releases-dump>");
        return 2;
}

static void Print(ImportResult result)
{
    Console.WriteLine($"Run {result.RunId}: {result.State}, data version {result.DataVersion}");
    foreach (var c in result.Counts)
    {
        Console.WriteLine($"  {c.Target}{(c.Scope is null ? "" : $" [{c.Scope}]")}: +{c.Inserted} ~{c.Updated} -{c.Deleted}");
    }
}
