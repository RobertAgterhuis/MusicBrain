using Microsoft.EntityFrameworkCore;
using Sonstellation.Application.Ports;
using Sonstellation.Infrastructure.Ingest;
using Sonstellation.Infrastructure.Ingest.MusicBrainz;
using Sonstellation.Infrastructure.Observability;
using Sonstellation.Infrastructure.Persistence;
using Sonstellation.Infrastructure.Platform;

// Ingest host (ADR 0014). Phase 1: one-shot runs from the command line.
//   dotnet run --project src/Sonstellation.Ingest -- migrate
//   dotnet run --project src/Sonstellation.Ingest -- musicbrainz <extracted-dump-dir>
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
    await scope.ServiceProvider.GetRequiredService<CatalogDbContext>().Database.MigrateAsync();
}

switch (command)
{
    case "migrate":
        Console.WriteLine("Catalog schema is up to date.");
        return 0;
    case "musicbrainz" when args.Length >= 2:
        var result = await host.Services.GetRequiredService<MusicBrainzPipeline>().RunAsync(args[1], CancellationToken.None);
        Console.WriteLine($"Run {result.RunId}: {result.State}, data version {result.DataVersion}");
        foreach (var c in result.Counts)
        {
            Console.WriteLine($"  {c.Target}{(c.Scope is null ? "" : $" [{c.Scope}]")}: +{c.Inserted} ~{c.Updated} -{c.Deleted}");
        }

        return 0;
    default:
        Console.WriteLine("Usage: Sonstellation.Ingest migrate | musicbrainz <extracted-dump-dir>");
        return 2;
}
