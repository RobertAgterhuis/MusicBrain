using Sonstellation.Domain.Catalog;
using Sonstellation.Domain.Common;
using Sonstellation.Domain.Query;

namespace Sonstellation.Application.Ports;

public enum QueryRunOutcome
{
    Done,

    /// <summary>The query took longer than the time-out and was stopped; nothing is returned (never a partial answer).</summary>
    TimedOut,

    /// <summary>Too many queries run at once; nothing ran. Try again shortly.</summary>
    Busy,
}

/// <summary>The artists a query found, in its order, at most the cap; <see cref="Truncated"/> when there were more.</summary>
public sealed record QueryRun(QueryRunOutcome Outcome, IReadOnlyList<Artist> Results, bool Truncated, DataVersion DataVersion);

/// <summary>
/// FR-080 / AI-04: runs a query that passed <see cref="QueryReader"/> and <see cref="QueryRules"/> against the catalogue — deterministically
/// (rule <c>query-execute-v1</c>), read-only, with a result cap and a time-out.
/// </summary>
public interface IQueryExecutor
{
    Task<QueryRun> RunAsync(InterpretedQuery query, int cap, CancellationToken cancellationToken);
}

/// <summary>The version of the executor's rule (named in API answers next to the reader's and validator's).</summary>
public static class QueryExecution
{
    public const string RuleVersion = "query-execute-v1";
}
