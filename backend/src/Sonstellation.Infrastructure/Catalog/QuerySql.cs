using System.Globalization;
using System.Text;
using Npgsql;
using NpgsqlTypes;
using Sonstellation.Domain.Catalog;
using Sonstellation.Domain.Query;

namespace Sonstellation.Infrastructure.Catalog;

/// <summary>
/// Rule <c>query-execute-v1</c> (FR-080): a validated query as one parameterised SELECT over the catalogue. Every value is a parameter;
/// only names from the domain's enums reach the SQL text. Each predicate is two-valued (<c>coalesce(…, false)</c>): an unknown country or
/// year never matches, also under <c>not</c>. Text compares without case; <c>contains</c> is a literal substring (no wildcards).
/// A relation predicate is an EXISTS over <c>catalog.relation</c> joined to the artist at its other end; a role matches when the relation's
/// role contains it; timing compares years with the parent relation (after: begins after the parent ended, or began when it has no end;
/// before: ends — or begins — before the parent began; overlapping: the year ranges meet; a missing begin year never matches).
/// Order: the query's order, then prominence (descending), then MBID; at most <c>cap + 1</c> rows so the caller knows there were more.
/// </summary>
public static class QuerySql
{
    public const string RuleVersion = Application.Ports.QueryExecution.RuleVersion;

    public static NpgsqlCommand Build(InterpretedQuery query, int cap)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentOutOfRangeException.ThrowIfLessThan(cap, 1);
        var b = new Builder();
        var where = b.Condition(query.Where, "a", null);
        var order = string.Join(", ", query.OrderBy.Select(o => Order(o)).Append("a.prominence DESC").Append("a.mbid"));
        var command = new NpgsqlCommand($"SELECT a.mbid FROM catalog.artist a WHERE {where} ORDER BY {order} LIMIT {(cap + 1).ToString(CultureInfo.InvariantCulture)}");
        foreach (var parameter in b.Parameters) command.Parameters.Add(parameter);
        return command;
    }

    private static string Order(QueryOrder o) => o.Field switch
    {
        QueryOrderField.Prominence => o.Descending ? "a.prominence DESC" : "a.prominence ASC",
        QueryOrderField.Name => o.Descending ? "lower(a.name) DESC" : "lower(a.name) ASC",
        QueryOrderField.BeginYear => o.Descending ? "a.begin_year DESC NULLS LAST" : "a.begin_year ASC NULLS LAST",
        _ => throw new ArgumentOutOfRangeException(nameof(o)),
    };

    /// <summary>MusicBrainz artist type as stored (Person, Group, …) for a query's lower-case kind.</summary>
    public static string StoredKind(string kind)
    {
        ArgumentNullException.ThrowIfNull(kind);
        var lower = kind.ToLowerInvariant();
        return string.Concat(lower[..1].ToUpperInvariant(), lower[1..]);
    }

    private sealed class Builder
    {
        private int _aliases;

        public List<NpgsqlParameter> Parameters { get; } = [];

        public string Condition(QueryCondition condition, string artist, string? parentRelation) => condition switch
        {
            QueryAll all => "(" + string.Join(" AND ", all.Items.Select(c => Condition(c, artist, parentRelation))) + ")",
            QueryAny any => "(" + string.Join(" OR ", any.Items.Select(c => Condition(c, artist, parentRelation))) + ")",
            QueryNot not => "(NOT " + Condition(not.Inner, artist, parentRelation) + ")",
            QueryFieldPredicate field => $"coalesce({Field(field, artist)}, false)",
            QueryRelationPredicate relation => Relation(relation, artist, parentRelation),
            _ => throw new ArgumentOutOfRangeException(nameof(condition)),
        };

        private string Relation(QueryRelationPredicate p, string artist, string? parent)
        {
            var n = ++_aliases;
            var r = $"r{n}";
            var t = $"t{n}";
            var (self, other) = p.Direction == QueryDirection.Outgoing ? ("from_id", "to_id") : ("to_id", "from_id");
            var sql = new StringBuilder();
            sql.Append(CultureInfo.InvariantCulture,
                $"EXISTS (SELECT 1 FROM catalog.relation {r} JOIN catalog.artist {t} ON {t}.mbid = {r}.{other} WHERE {r}.{self} = {artist}.mbid AND {r}.type = {Param(p.Type.WireName())}");
            if (p.Role is not null) sql.Append(CultureInfo.InvariantCulture, $" AND coalesce(strpos(lower({r}.role), lower({Param(p.Role)})) > 0, false)");
            if (p.TargetKind == QueryTargetKind.Person) sql.Append(CultureInfo.InvariantCulture, $" AND {t}.kind = 'Person'");
            if (p.TargetKind == QueryTargetKind.Group) sql.Append(CultureInfo.InvariantCulture, $" AND {t}.kind IN ('Group', 'Orchestra', 'Choir')");
            if (p.Timing is { } timing && parent is not null) sql.Append(" AND ").Append(Timing(timing, r, parent));
            if (p.Where is not null) sql.Append(" AND ").Append(Condition(p.Where, t, r));
            sql.Append(')');
            return sql.ToString();
        }

        private static string Timing(QueryTiming timing, string r, string parent) => timing switch
        {
            QueryTiming.After => $"coalesce({r}.begin_year > coalesce({parent}.end_year, {parent}.begin_year), false)",
            QueryTiming.Before => $"coalesce(coalesce({r}.end_year, {r}.begin_year) < {parent}.begin_year, false)",
            QueryTiming.Overlapping =>
                $"coalesce({r}.begin_year <= coalesce({parent}.end_year, 9999) AND coalesce({r}.end_year, 9999) >= {parent}.begin_year, false)",
            _ => throw new ArgumentOutOfRangeException(nameof(timing)),
        };

        private string Field(QueryFieldPredicate p, string a) => p.Field switch
        {
            QueryField.Kind => Text($"{a}.kind", p, StoredKind),
            QueryField.Country => Text($"{a}.country_code", p, v => v.ToUpperInvariant()),
            QueryField.GenreFamily => Text($"{a}.primary_genre_family", p, v => QueryRules.Family(v)?.ToString() ?? v),
            QueryField.Genre => Genre(p, a),
            QueryField.Name => p.Op == QueryOp.Contains
                ? $"strpos(lower({a}.name), lower({Param(((QueryText)p.Value).Value)})) > 0"
                : $"lower({a}.name) = lower({Param(((QueryText)p.Value).Value)})",
            QueryField.BeginYear => Year($"{a}.begin_year", p),
            QueryField.EndYear => Year($"{a}.end_year", p),
            _ => throw new ArgumentOutOfRangeException(nameof(p)),
        };

        private string Text(string column, QueryFieldPredicate p, Func<string, string> stored) => (p.Op, p.Value) switch
        {
            (QueryOp.Eq, QueryText t) => $"{column} = {Param(stored(t.Value))}",
            (QueryOp.Neq, QueryText t) => $"{column} <> {Param(stored(t.Value))}",
            (QueryOp.In, QueryTexts ts) => $"{column} = ANY({Param(ts.Values.Select(stored).ToArray())})",
            _ => throw new ArgumentOutOfRangeException(nameof(p)),
        };

        private string Genre(QueryFieldPredicate p, string a)
        {
            var values = p.Value switch
            {
                QueryText t => [t.Value.ToLowerInvariant()],
                QueryTexts ts => ts.Values.Select(v => v.ToLowerInvariant()).ToArray(),
                _ => throw new ArgumentOutOfRangeException(nameof(p)),
            };
            var exists = $"EXISTS (SELECT 1 FROM catalog.artist_genre g WHERE g.artist_mbid = {a}.mbid AND lower(g.genre) = ANY({Param(values)}))";
            return p.Op == QueryOp.Neq ? $"NOT {exists}" : exists;
        }

        private string Year(string column, QueryFieldPredicate p) => (p.Op, p.Value) switch
        {
            (QueryOp.Eq, QueryYear y) => $"{column} = {Param(y.Value)}",
            (QueryOp.Neq, QueryYear y) => $"{column} <> {Param(y.Value)}",
            (QueryOp.Gte, QueryYear y) => $"{column} >= {Param(y.Value)}",
            (QueryOp.Lte, QueryYear y) => $"{column} <= {Param(y.Value)}",
            (QueryOp.Between, QueryYearRange r) => $"{column} BETWEEN {Param(r.From)} AND {Param(r.To)}",
            _ => throw new ArgumentOutOfRangeException(nameof(p)),
        };

        private string Param(string value) => Add(new NpgsqlParameter { Value = value, NpgsqlDbType = NpgsqlDbType.Text });

        private string Param(string[] values) => Add(new NpgsqlParameter { Value = values, NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Text });

        private string Param(int value) => Add(new NpgsqlParameter { Value = (short)value, NpgsqlDbType = NpgsqlDbType.Smallint });

        private string Add(NpgsqlParameter parameter)
        {
            parameter.ParameterName = "p" + Parameters.Count.ToString(CultureInfo.InvariantCulture);
            Parameters.Add(parameter);
            return "@" + parameter.ParameterName;
        }
    }
}
