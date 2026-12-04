using Microsoft.Extensions.DependencyInjection;

namespace Sonstellation.Infrastructure.Ingest;

/// <summary>Gives a pipeline run its own DI scope (and DbContext) for the run log, independent of the run's bulk SQL connection.</summary>
public sealed class ImportRunLogFactory(IServiceScopeFactory scopes)
{
    internal ImportRunLogScope Create()
    {
        var scope = scopes.CreateAsyncScope();
        return new ImportRunLogScope(scope, scope.ServiceProvider.GetRequiredService<ImportRunLog>());
    }
}

internal sealed class ImportRunLogScope(AsyncServiceScope scope, ImportRunLog run) : IAsyncDisposable
{
    public ImportRunLog Run { get; } = run;

    public ValueTask DisposeAsync() => scope.DisposeAsync();
}
