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
        services.AddSingleton<IDatabaseMaintenance, DeferredDatabaseMaintenance>();
        services.AddSingleton<IJobRunner, DownloadJobRunner>();
        services.AddSingleton<IJobRunner, ImportJobRunner>();
        services.AddSingleton<IJobRunner, MaintenanceJobRunner>();
        services.AddSingleton<DataFolderCleanup>();
        services.AddSingleton<IJobCleanup>(sp => sp.GetRequiredService<DataFolderCleanup>());
        services.AddSingleton<JobHousekeeping>();
        services.AddSingleton<JobProcessor>();
        return services;
    }
}
