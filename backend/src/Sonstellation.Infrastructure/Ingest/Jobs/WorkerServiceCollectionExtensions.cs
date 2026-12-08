using Microsoft.Extensions.DependencyInjection;
using Sonstellation.Application.Ops;
using Sonstellation.Application.Ports;
using Sonstellation.Infrastructure.Ops;

namespace Sonstellation.Infrastructure.Ingest.Jobs;

public static class WorkerServiceCollectionExtensions
{
    /// <summary>
    /// The worker's job runners (ADR 0018). Call after <see cref="IngestServiceCollectionExtensions.AddSonstellationIngest"/>, which registers
    /// the pipelines and the job queue.
    /// </summary>
    public static IServiceCollection AddSonstellationWorker(
        this IServiceCollection services, WorkerOptions options, KeycloakAdminOptions? keycloak = null, JobProcessorOptions? processor = null,
        KeycloakAdminOptions? invitations = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        services.AddSingleton(options);
        services.AddSingleton(processor ?? JobProcessorOptions.Default);
        services.AddSingleton(sp => new SourceDownloader(new HttpClient(SourceDownloader.CreateHandler()) { Timeout = Timeout.InfiniteTimeSpan }, options));
        services.AddSingleton<DumpSources>();
        services.AddSingleton<IDiskSpace, FileSystemDiskSpace>();
        services.AddSingleton<IDatabaseMaintenance>(sp => new PostgresDatabaseMaintenance(
            sp.GetRequiredService<Npgsql.NpgsqlDataSource>(), options, sp.GetRequiredService<IDiskSpace>()));
        services.AddSingleton<IJobRunner, DownloadJobRunner>();
        services.AddSingleton<IJobRunner, ImportJobRunner>();
        services.AddSingleton<IJobRunner, MaintenanceJobRunner>();
        // Slice 4.2: the control lane (probe for the setup's disk check, the first administrator in Keycloak) and the setup's settings.
        services.AddSingleton<IJobRunner, ProbeJobRunner>();
        services.AddSingleton<IJobRunner, FirstAdminJobRunner>();
        services.AddSingleton<IIdentityAdmin>(sp => new KeycloakAdminClient(
            new HttpClient(KeycloakAdminClient.CreateHandler()) { Timeout = TimeSpan.FromSeconds(30) }, keycloak, sp.GetRequiredService<TimeProvider>()));
        // ADR 0018 "Review of 4.2": the setup client's rights end with setup, whether or not a first-admin job ever succeeded.
        services.AddSingleton<SetupAccessRevoker>();
        // Slice 4.9 (D-60, ADR 0021): invited accounts, through the lasting client that may manage the realm's users and nothing else — a
        // second client, so the setup client's rights can end with setup as before.
        services.AddSingleton<IInvitationAccounts>(sp => new KeycloakAdminClient(
            new HttpClient(KeycloakAdminClient.CreateHandler()) { Timeout = TimeSpan.FromSeconds(30) }, invitations, sp.GetRequiredService<TimeProvider>()));
        services.AddSingleton<IJobRunner, Sonstellation.Application.Access.InviteAccountJobRunner>();
        // ADR 0021 "Addresses of adopted entries": between control jobs the worker asks the realm for the address of entries that lack one.
        services.AddSingleton<Sonstellation.Application.Access.EntryAddressResolver>();
        services.AddSingleton<WikimediaUserAgentSource>();
        services.AddSingleton<IJobRunner, UpdateCheckJobRunner>();
        // Slices 4.3, 4.4: the worker's disk probe and its daily update check (rule update-check-schedule-v1), run from the worker loop.
        services.AddSingleton<IWorkerDiskProbe>(sp => new WorkerDiskProbe(options, sp.GetRequiredService<IDiskSpace>()));
        services.AddSingleton<IRandomSource, Platform.SplitMixRandomSource>();
        services.AddSingleton<WorkerSchedule>();
        services.AddSingleton<DataFolderCleanup>();
        services.AddSingleton<IJobCleanup>(sp => sp.GetRequiredService<DataFolderCleanup>());
        services.AddSingleton<JobHousekeeping>();
        services.AddSingleton<JobProcessor>();
        return services;
    }
}
