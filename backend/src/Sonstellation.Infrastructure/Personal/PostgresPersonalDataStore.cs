using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Personal;

namespace Sonstellation.Infrastructure.Personal;

/// <summary>
/// NFR-06: the owner's whole personal layer. The export lists the tables of schema <c>personal</c> from the catalog and reads each under
/// row-level security as the owner, so a table added later is exported without a code change (and a test fails if one is not). Deleting the
/// account row removes every owned row through the ON DELETE CASCADE chain, in the same transaction.
/// </summary>
public sealed partial class PostgresPersonalDataStore(PersonalSession session) : IPersonalDataStore
{
    public Task<IReadOnlyList<OwnedTable>> ExportAsync(UserId owner, CancellationToken cancellationToken) =>
        session.AsOwnerAsync<IReadOnlyList<OwnedTable>>(owner, async (db, ct) =>
        {
            var names = await db.Database.SqlQuery<string>($"""
                SELECT table_name AS "Value" FROM information_schema.tables
                WHERE table_schema = 'personal' AND table_type = 'BASE TABLE' AND table_name <> '__ef_migrations_history'
                ORDER BY table_name
                """).ToListAsync(ct).ConfigureAwait(false);
            var tables = new List<OwnedTable>(names.Count);
            foreach (var name in names)
            {
                // Names come from the catalog, and only plain identifiers are ever interpolated.
                if (!Identifier().IsMatch(name)) throw new InvalidOperationException($"Unexpected personal table name '{name}'.");
#pragma warning disable EF1002 // the identifier is checked above; there is no user input in this statement
                var json = await db.Database.SqlQueryRaw<string>(
                    $"""SELECT coalesce(json_agg(r ORDER BY r::text), '[]'::json)::text AS "Value" FROM (SELECT to_jsonb(t) AS r FROM personal."{name}" t) x""")
                    .SingleAsync(ct).ConfigureAwait(false);
#pragma warning restore EF1002
                tables.Add(new OwnedTable(name, json));
            }

            return tables;
        }, cancellationToken);

    public Task<bool> DeleteAccountAsync(UserId owner, CancellationToken cancellationToken) =>
        session.AsOwnerAsync(owner, async (db, ct) =>
            await db.Database.ExecuteSqlAsync($"DELETE FROM personal.user_account WHERE id = {owner.Value}", ct).ConfigureAwait(false) > 0,
            cancellationToken);

    [GeneratedRegex("^[a-z_][a-z0-9_]{0,62}$")]
    private static partial Regex Identifier();
}
