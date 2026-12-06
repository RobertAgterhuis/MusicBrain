using Sonstellation.Application.Personal;

namespace Sonstellation.Api.Endpoints;

/// <summary>NFR-06 / D-38: runs the trail retention shortly after start-up and then once a day (on the injected clock).</summary>
internal sealed partial class TrailRetentionWorker(IServiceScopeFactory scopes, TimeProvider time, ILogger<TrailRetentionWorker> log) : BackgroundService
{
    public static readonly TimeSpan FirstRun = TimeSpan.FromMinutes(1);
    public static readonly TimeSpan Interval = TimeSpan.FromDays(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(FirstRun, time, stoppingToken);
            using var timer = new PeriodicTimer(Interval, time);
            do
            {
                await RunOnceAsync(stoppingToken);
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutting down.
        }
    }

    internal async Task RunOnceAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var deleted = await scope.ServiceProvider.GetRequiredService<TrailRetentionJob>().RunAsync(cancellationToken);
            Deleted(log, deleted);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Failed(log, ex);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Trail retention deleted {Count} trails (trail-retention-v1).")]
    private static partial void Deleted(ILogger logger, int count);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Trail retention failed; it runs again tomorrow.")]
    private static partial void Failed(ILogger logger, Exception exception);
}
