using System.Globalization;
using Npgsql;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Catalog;
using Sonstellation.Domain.Query;

namespace Sonstellation.Infrastructure.Catalog;

/// <summary>
/// FR-080: runs <see cref="QuerySql"/> in a read-only transaction with a statement time-out (<see cref="QueryOptions.TimeoutMs"/>) and no
/// parallel workers; a query that hits the time-out is reported as timed out, never as a partial answer. At most
/// <see cref="QueryOptions.MaxConcurrent"/> queries run at once across the process; another one is answered busy at once, so expensive
/// queries cannot hold the shared connection pool (security review 3.7, H1). The found artists come back in the query's order.
/// </summary>
public sealed class PostgresQueryExecutor(NpgsqlDataSource dataSource, IGraphReadModel graph, QueryOptions options) : IQueryExecutor, IDisposable
{
    private const string QueryCanceled = "57014";

    private readonly SemaphoreSlim _running = new(options.MaxConcurrent, options.MaxConcurrent);

    public async Task<QueryRun> RunAsync(InterpretedQuery query, int cap, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (!await _running.WaitAsync(0, cancellationToken).ConfigureAwait(false))
        {
            return new QueryRun(QueryRunOutcome.Busy, [], false, await graph.GetDataVersionAsync(cancellationToken).ConfigureAwait(false));
        }

        try
        {
            return await RunGatedAsync(query, cap, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _running.Release();
        }
    }

    public void Dispose() => _running.Dispose();

    private async Task<QueryRun> RunGatedAsync(InterpretedQuery query, int cap, CancellationToken cancellationToken)
    {
        var version = await graph.GetDataVersionAsync(cancellationToken).ConfigureAwait(false);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var tx = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await using (var setup = new NpgsqlCommand(
            "SET TRANSACTION READ ONLY; SET LOCAL max_parallel_workers_per_gather = 0; " +
            $"SET LOCAL statement_timeout = {options.TimeoutMs.ToString(CultureInfo.InvariantCulture)}", connection, tx))
        {
            await setup.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        var ids = new List<Guid>();
        try
        {
            await using var command = QuerySql.Build(query, cap);
            command.Connection = connection;
            command.Transaction = tx;
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false)) ids.Add(reader.GetGuid(0));
        }
        catch (PostgresException ex) when (ex.SqlState == QueryCanceled && !cancellationToken.IsCancellationRequested)
        {
            return new QueryRun(QueryRunOutcome.TimedOut, [], false, version);
        }

        var truncated = ids.Count > cap;
        var kept = ids.Take(cap).ToArray();
        var artists = (await PostgresGraphReadModel.ReadArtistsAsync(connection, kept, cancellationToken).ConfigureAwait(false))
            .ToDictionary(a => a.Id.Value);
        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
        return new QueryRun(QueryRunOutcome.Done, [.. kept.Where(artists.ContainsKey).Select(id => artists[id])], truncated, version);
    }
}

/// <summary>FR-080 limits: the server's result cap (a query's own limit is lowered to it), the statement time-out and how many run at once.</summary>
public sealed record QueryOptions(int ResultCap = 50, int TimeoutMs = 3000, int MaxConcurrent = 4);
