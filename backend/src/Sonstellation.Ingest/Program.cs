using Microsoft.EntityFrameworkCore;
using Sonstellation.Application.Ports;
using Sonstellation.Infrastructure.Ingest;
using Sonstellation.Infrastructure.Admin;
using Sonstellation.Infrastructure.Ingest.Discogs;
using Sonstellation.Infrastructure.Ingest.Jobs;
using Sonstellation.Infrastructure.Ingest.MusicBrainz;
using Sonstellation.Infrastructure.Ingest.Wikimedia;
using Npgsql;
using Sonstellation.Infrastructure.Observability;
using Sonstellation.Infrastructure.Ops;
using Sonstellation.Infrastructure.Persistence;
using Sonstellation.Infrastructure.Platform;

// Ingest host (ADR 0014). Phase 1: one-shot runs from the command line.
//   dotnet run --project src/Sonstellation.Ingest -- migrate
//   dotnet run --project src/Sonstellation.Ingest -- musicbrainz <extracted-dump-dir>
//   dotnet run --project src/Sonstellation.Ingest -- wikimedia-fetch <snapshot-dir> [--top N]   (network; needs Wikimedia__UserAgent)
//   dotnet run --project src/Sonstellation.Ingest -- wikimedia <snapshot-dir>                    (after a MusicBrainz import)
//   dotnet run --project src/Sonstellation.Ingest -- discogs <discogs_YYYYMMDD_releases.xml.gz>  (after a MusicBrainz import)
//   dotnet run --project src/Sonstellation.Ingest -- list-user <address> <role> [--subject <id>] (Development only: an existing Keycloak
//                                                                 account on the user list, slice 4.9; infra/keycloak/provision-dev-users.sh)
//   add --allow-large-delete to an import when the source really shrank by more than 5 % (rule delete-guard-v1)
//   dotnet run --project src/Sonstellation.Ingest -- worker      (D-50, ADR 0018: long-running; a data lane for download/import/maintenance/
//                                                                 update-check and a control lane for probe/first-admin jobs, rule job-lane-v1)
// Scheduled work: the worker loop enqueues the daily update check itself (rule update-check-schedule-v1, ops.schedule; no Quartz.NET, ADR 0018).
var builder = Host.CreateApplicationBuilder(args);
var connectionString = builder.Configuration.GetConnectionString("Sonstellation")
    ?? throw new InvalidOperationException("Set ConnectionStrings__Sonstellation in the environment (ADR 0009).");
var command = args.FirstOrDefault(a => !a.StartsWith('-')) ?? "help";
// Rule delete-guard-v1: an import that would delete more than 5 % of the artists or relations is rolled back unless this flag is given.
var importOptions = new ImportOptions(AllowLargeDelete: args.Contains("--allow-large-delete"));

builder.Services.AddSonstellationObservability(builder.Configuration, "sonstellation-ingest");
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<IIdGenerator, GuidV7IdGenerator>();
builder.Services.AddSonstellationIngest(connectionString);
if (command == "worker")
{
    // ADR 0018 §5: the worker reads job payloads the API encrypted, so it shares the API's key ring.
    builder.Services.AddSonstellationDataProtection(builder.Configuration, requireProtectedKeyRing: !builder.Environment.IsDevelopment());
    builder.Services.AddSonstellationWorker(WorkerOptions.FromConfiguration(builder.Configuration, builder.Environment.EnvironmentName),
        KeycloakAdminOptions.FromConfiguration(builder.Configuration),
        invitations: KeycloakAdminOptions.InvitationsFromConfiguration(builder.Configuration));
    builder.Services.AddHostedService<Sonstellation.Ingest.JobWorkerService>();
    // A stopping worker releases its job (running → queued); give that write time.
    builder.Services.Configure<HostOptions>(o => o.ShutdownTimeout = TimeSpan.FromSeconds(30));
}

using var host = builder.Build();

await using (var scope = host.Services.CreateAsyncScope())
{
    // Ingest owns the catalog schema (ADR 0002): it applies pending migrations before anything else.
    // Migrations may backfill millions of rows on the full dump (D-11), far beyond the 30 s default command timeout.
    var catalog = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();
    catalog.Database.SetCommandTimeout(TimeSpan.FromMinutes(30));
    await catalog.Database.MigrateAsync();
    await scope.ServiceProvider.GetRequiredService<Sonstellation.Infrastructure.Admin.AdminDbContext>().Database.MigrateAsync();
    await scope.ServiceProvider.GetRequiredService<Sonstellation.Infrastructure.Personal.PersonalDbContext>().Database.MigrateAsync();
    await scope.ServiceProvider.GetRequiredService<OpsDbContext>().Database.MigrateAsync();
}

// Slice 4.2: an installation whose catalogue was imported from the command line is adopted as set up (rule installation-v2), so the setup
// screen never appears over a filled database. The migration does this once; this covers imports made since, e.g. the musicbrainz command.
var installation = host.Services.GetRequiredService<IInstallationStore>();
if (await installation.AdoptIfImportedAsync(CancellationToken.None)) Console.WriteLine("Installation adopted as set up: a MusicBrainz import exists.");

switch (command)
{
    case "migrate":
        Console.WriteLine("Catalog, admin, personal and ops schemas are up to date.");
        return 0;
    case "worker":
        await host.RunAsync();
        return 0;
    case "musicbrainz" when args.Length >= 2:
        Print(await host.Services.GetRequiredService<MusicBrainzPipeline>().RunAsync(args[1], importOptions, CancellationToken.None));
        await installation.AdoptIfImportedAsync(CancellationToken.None);
        return 0;
    case "wikimedia" when args.Length >= 2:
        Print(await host.Services.GetRequiredService<WikimediaPipeline>().RunAsync(args[1], importOptions, CancellationToken.None));
        return 0;
    case "discogs" when args.Length >= 2:
        Print(await host.Services.GetRequiredService<DiscogsPipeline>().RunAsync(args[1], importOptions, CancellationToken.None));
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

            // No automatic redirects: the fetcher checks every hop against the Wikimedia hosts (ADR 0018 §4).
            using var http = new HttpClient(SourceDownloader.CreateHandler()) { Timeout = TimeSpan.FromSeconds(90) };
            var fetcher = new WikimediaFetcher(http, options, TimeProvider.System, host.Services.GetRequiredService<ILogger<WikimediaFetcher>>());
            Console.WriteLine($"Snapshot {await fetcher.FetchAsync(qids, args[1], CancellationToken.None)} written to {args[1]} ({qids.Count} artists).");
            return 0;
        }

    case "list-user" when args.Length >= 3:
        {
            // Development and tests only (slice 4.9): puts a sign-in account that exists in Keycloak on the user list with a role, so the
            // e2e accounts of a developer stack get in without anybody editing a table. Not a security boundary — whoever can run this
            // holds the database's connection string already — but an installation's way in is setup's first administrator or the
            // break-glass account, and its user list is kept on the screen, with an audit row per change.
            if (!builder.Environment.IsDevelopment() && !builder.Environment.IsEnvironment("Testing"))
            {
                Console.Error.WriteLine("list-user is a developer command (DOTNET_ENVIRONMENT=Development). On an installation use the screen \"Users and rights\".");
                return 2;
            }

            var address = Sonstellation.Domain.Access.ListAddress.Normalise(args[1]);
            var role = Sonstellation.Domain.Access.AccessNames.ParseRole(args[2]);
            if (address is null || role is null)
            {
                Console.Error.WriteLine("Usage: list-user <e-mail address> <user|data-manager|administrator> [--subject <account id>]");
                return 2;
            }

            var subject = args.SkipWhile(a => a != "--subject").Skip(1).FirstOrDefault();
            if (string.IsNullOrWhiteSpace(subject))
            {
                // Without a subject the account is looked up by its address, through the invitations client (the realm's users and nothing else).
                using var http = new HttpClient(KeycloakAdminClient.CreateHandler()) { Timeout = TimeSpan.FromSeconds(30) };
                var accounts = new KeycloakAdminClient(http, KeycloakAdminOptions.InvitationsFromConfiguration(builder.Configuration), TimeProvider.System);
                subject = (await accounts.FindAsync(address, CancellationToken.None))?.Id;
                if (subject is null)
                {
                    Console.Error.WriteLine($"No sign-in account for {address} in Keycloak: create it first (infra/keycloak/provision-dev-users.sh), or pass --subject.");
                    return 1;
                }
            }

            var list = host.Services.GetRequiredService<IAccessStore>();
            // What the list held before, to say what this run changed (a developer command: nobody else writes the list meanwhile).
            var before = (await list.ListAsync(CancellationToken.None)).Where(e => e.Subject == subject || e.Email == address).ToList();
            var listed = await list.EnsureListedAsync(address, subject, role.Value, "developer command",
                host.Services.GetRequiredService<IIdGenerator>().NewId(), TimeProvider.System.GetUtcNow(), CancellationToken.None);
            var was = before.FirstOrDefault(e => e.Id == listed.Id);
            var changes = new List<string>();
            if (was is null) changes.Add("added");
            if (was is not null && was.Role != listed.Role) changes.Add($"role raised from {Sonstellation.Domain.Access.AccessNames.Of(was.Role)}");
            if (was is { Email: null } && listed.Email is not null) changes.Add("address recorded on an entry that had none");
            if (was is { Subject: null } && listed.Subject is not null) changes.Add("account recorded on the invitation");
            if (before.Any(e => e.Id != listed.Id) && listed.Email == address && was is { Email: null }) changes.Add("the invitation that held the address removed");
            Console.WriteLine($"{address}: on the user list as {Sonstellation.Domain.Access.AccessNames.Of(listed.Role)} ({Sonstellation.Domain.Access.AccessNames.Of(listed.Status)}); "
                + (changes.Count == 0 ? "nothing changed." : string.Join(", ", changes) + "."));
            if (listed.Subject != subject)
            {
                // Found by its address, bound to another account (an account that was made anew at the provider, typically): this account has
                // no access, whatever the line above says. An identity is never moved, so only removing that entry helps.
                Console.Error.WriteLine($"{address}: that entry belongs to another sign-in account than the one asked for, which is therefore NOT on the list. "
                    + "Remove the entry on the screen \"Users and rights\" (or with the break-glass account) and run this again.");
                return 1;
            }

            if (listed.Email != address)
            {
                // Not an error for the role, but the caller asked for this address: say why the entry does not show it.
                Console.WriteLine($"{address}: the entry of this account does not carry this address (it has another one, or another entry holds it).");
            }

            return 0;
        }

    default:
        Console.WriteLine("Usage: Sonstellation.Ingest migrate | worker | musicbrainz <extracted-dump-dir> | wikimedia-fetch <snapshot-dir> [--top N] | wikimedia <snapshot-dir> | discogs <releases-dump>");
        Console.WriteLine("       Development only: list-user <e-mail address> <user|data-manager|administrator> [--subject <account id>]");
        Console.WriteLine("       Imports refuse to delete more than 5 % of the artists or relations (delete-guard-v1); add --allow-large-delete when the source really shrank.");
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
