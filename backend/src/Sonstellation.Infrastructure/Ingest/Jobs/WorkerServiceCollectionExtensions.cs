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
    public static IServiceCollection AddSonstellationWorker(this IServiceCollection services, WorkerOptions options, JobProcessorOptions? processor = null)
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
