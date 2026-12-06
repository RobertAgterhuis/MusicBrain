using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Sonstellation.Infrastructure.Personal;

/// <summary>
/// NFR-05 (security review, slice 3.1): the API's database login bypasses row-level security, so a query on <see cref="PersonalDbContext"/>
/// outside <see cref="PersonalSession"/> would see every person's rows. This interceptor makes that impossible: any command run by the
/// context outside a unit of work throws. Registered for the API only; the migrator (Ingest) uses the context without it.
/// </summary>
public sealed class PersonalSessionGuard : DbCommandInterceptor
{
    public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result) =>
        Check(eventData, () => base.ReaderExecuting(command, eventData, result));

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default) =>
        Check(eventData, () => base.ReaderExecutingAsync(command, eventData, result, cancellationToken));

    public override InterceptionResult<int> NonQueryExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<int> result) =>
        Check(eventData, () => base.NonQueryExecuting(command, eventData, result));

    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default) =>
        Check(eventData, () => base.NonQueryExecutingAsync(command, eventData, result, cancellationToken));

    public override InterceptionResult<object> ScalarExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<object> result) =>
        Check(eventData, () => base.ScalarExecuting(command, eventData, result));

    public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<object> result, CancellationToken cancellationToken = default) =>
        Check(eventData, () => base.ScalarExecutingAsync(command, eventData, result, cancellationToken));

    private static T Check<T>(CommandEventData eventData, Func<T> next)
    {
        ArgumentNullException.ThrowIfNull(eventData);
        if (eventData.Context is PersonalDbContext { InSession: false })
        {
            throw new InvalidOperationException("Schema personal is reachable only through PersonalSession (NFR-05).");
        }

        return next();
    }
}
