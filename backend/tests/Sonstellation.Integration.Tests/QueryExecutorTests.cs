using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Catalog;
using Sonstellation.Domain.Query;
using Sonstellation.Infrastructure.Catalog;

namespace Sonstellation.Integration.Tests;

/// <summary>
/// FR-080 / rule query-execute-v1 on PostgreSQL: a small hand-made catalogue (with missing countries, years and roles on purpose), each query
/// run by the SQL executor and by a reference evaluator written from the rule's text — both must find the same artists in the same order.
/// Also the cap, the time-out and parameters that stay values.
/// </summary>
public sealed class QueryExecutorTests(CatalogDatabase db) : IClassFixture<CatalogDatabase>, IAsyncLifetime
{
    private static readonly Guid Run = Guid.Parse("00000000-0000-4000-8000-0000000000ff");
    private static readonly List<A> Artists =
    [
        new(1, "Group", "The Fall", "GB", 1976, 2018, "Punk", 0.90, ["post-punk"]),
        new(2, "Group", "Joy Division", "GB", 1976, 1980, "Punk", 0.80, ["post-punk", "gothic rock"]),
        new(3, "Group", "Weather Report", "US", 1970, 1986, "Jazz", 0.70, ["jazz fusion"]),
        new(4, "Group", "Can", "DE", 1968, 1979, "Rock", 0.60, ["krautrock"]),
        new(5, "Group", "New Order", "GB", 1980, null, "Electronic", 0.85, ["synth-pop", "post-punk"]),
        new(6, "Person", "Karl Burns", "GB", 1958, null, null, 0.20, []),
        new(7, "Person", "Stephen Morris", "GB", 1957, null, null, 0.30, []),
        new(8, "Person", "Jaki Liebezeit", "DE", 1938, 2017, null, 0.35, []),
        new(9, "Person", "Unknown Drummer", null, null, null, null, 0.05, []),
        new(10, "Person", "Producer Pete", "US", null, null, null, 0.10, []),
        new(11, "Group", "Sunn", "US", 1998, null, "Metal", 0.50, ["drone metal"]),
        new(12, "Orchestra", "Orkest", "NL", 1888, null, "Classical", 0.40, []),
        new(13, "Group", "Weather Girls", null, 1977, 1991, null, 0.70, []),
    ];

    private static readonly List<R> Relations =
    [
        new(1, "member_of", "drums (drum set)", 6, 1, 1977, 1979),
        new(2, "member_of", "drums", 6, 3, 1985, 1986),
        new(3, "member_of", "drums", 7, 2, 1976, 1980),
        new(4, "member_of", "drums, original", 7, 5, 1980, null),
        new(5, "member_of", "drums", 8, 4, 1968, 1979),
        new(6, "member_of", null, 9, 2, null, null),
        new(7, "credit", "producer", 10, 1, 1980, null),
        new(8, "credit", "engineer", 10, 11, 2003, 2003),
        new(9, "collaboration", null, 8, 3, 1999, 1999),
        new(10, "member_of", "drums", 9, 13, null, 1990),
        new(11, "influenced_by", null, 11, 4, null, null),
    ];

    public static TheoryData<string, string> Queries => new()
    {
        { "kind", """{"field":"kind","op":"eq","value":"group"}""" },
        { "kind not", """{"field":"kind","op":"neq","value":"Person"}""" },
        { "kinds", """{"field":"kind","op":"in","value":["orchestra","person"]}""" },
        { "country", """{"field":"country","op":"eq","value":"gb"}""" },
        { "not country (unknown stays out)", """{"not":{"field":"country","op":"eq","value":"GB"}}""" },
        { "country neq", """{"field":"country","op":"neq","value":"GB"}""" },
        { "countries", """{"field":"country","op":"in","value":["DE","NL"]}""" },
        { "family", """{"field":"genreFamily","op":"eq","value":"punk"}""" },
        { "families", """{"field":"genreFamily","op":"in","value":["Jazz","Metal"]}""" },
        { "family neq", """{"field":"genreFamily","op":"neq","value":"Punk"}""" },
        { "genre", """{"field":"genre","op":"eq","value":"Post-Punk"}""" },
        { "genres", """{"field":"genre","op":"in","value":["krautrock","drone metal"]}""" },
        { "genre neq", """{"field":"genre","op":"neq","value":"post-punk"}""" },
        { "name", """{"field":"name","op":"eq","value":"can"}""" },
        { "name contains", """{"field":"name","op":"contains","value":"WEATHER"}""" },
        { "name contains literal %", """{"field":"name","op":"contains","value":"%a"}""" },
        { "begin eq", """{"field":"beginYear","op":"eq","value":1976}""" },
        { "begin neq", """{"field":"beginYear","op":"neq","value":1976}""" },
        { "begin gte", """{"field":"beginYear","op":"gte","value":1977}""" },
        { "end lte", """{"field":"endYear","op":"lte","value":1986}""" },
        { "end between", """{"field":"endYear","op":"between","value":[1979,1986]}""" },
        { "not end", """{"not":{"field":"endYear","op":"lte","value":1986}}""" },
        { "any", """{"any":[{"field":"country","op":"eq","value":"DE"},{"field":"genreFamily","op":"eq","value":"Metal"}]}""" },
        { "groups with a member", """{"relation":{"type":"member_of","direction":"incoming"},"target":{"kind":"person"}}""" },
        { "groups with a drummer", """{"all":[{"field":"kind","op":"eq","value":"group"},{"relation":{"type":"member_of","direction":"incoming","role":"Drums"},"target":{"kind":"person"}}]}""" },
        { "member of a group", """{"relation":{"type":"member_of","direction":"outgoing"},"target":{"kind":"group"}}""" },
        { "member of any", """{"relation":{"type":"member_of","direction":"outgoing"},"target":{"kind":"any"}}""" },
        { "produced", """{"relation":{"type":"credit","direction":"incoming","role":"producer"},"target":{}}""" },
        { "credited", """{"relation":{"type":"credit","direction":"outgoing"},"target":{"where":{"field":"genreFamily","op":"eq","value":"Metal"}}}""" },
        { "no relation of a type", """{"not":{"relation":{"type":"member_of","direction":"incoming"},"target":{}}}""" },
        { "drummer later in jazz (example)", """{"all":[{"field":"kind","op":"eq","value":"group"},{"field":"country","op":"eq","value":"GB"},{"field":"genre","op":"eq","value":"post-punk"},{"relation":{"type":"member_of","direction":"incoming","role":"drums"},"target":{"kind":"person","where":{"relation":{"type":"member_of","direction":"outgoing","timing":"after"},"target":{"kind":"group","where":{"field":"genreFamily","op":"eq","value":"Jazz"}}}}}]}""" },
        { "drummer before", """{"relation":{"type":"member_of","direction":"incoming"},"target":{"where":{"relation":{"type":"member_of","direction":"outgoing","timing":"before"},"target":{}}}}""" },
        { "drummer overlapping", """{"relation":{"type":"member_of","direction":"incoming"},"target":{"where":{"relation":{"type":"member_of","direction":"outgoing","timing":"overlapping"},"target":{}}}}""" },
        { "drummer after (open end)", """{"relation":{"type":"member_of","direction":"incoming"},"target":{"where":{"relation":{"type":"member_of","direction":"outgoing","timing":"after"},"target":{}}}}""" },
        { "three deep", """{"relation":{"type":"member_of","direction":"incoming"},"target":{"where":{"relation":{"type":"member_of","direction":"outgoing"},"target":{"where":{"relation":{"type":"influenced_by","direction":"incoming"},"target":{}}}}}}""" },
        { "collaborated with a jazz group", """{"relation":{"type":"collaboration","direction":"outgoing"},"target":{"where":{"field":"genreFamily","op":"eq","value":"Jazz"}}}""" },
    };

    public Task InitializeAsync() => SeedAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Theory]
    [MemberData(nameof(Queries))]
    public async Task The_sql_finds_what_the_rule_says_in_the_same_order(string name, string where)
    {
        foreach (var order in new[] { "", ""","orderBy":[{"field":"name","direction":"asc"}]""", ""","orderBy":[{"field":"beginYear","direction":"desc"}]""",
                     ""","orderBy":[{"field":"prominence","direction":"asc"}]""" })
        {
            var query = Query(where, order);
            Assert.Empty(QueryRules.Validate(query));
            var run = await Executor().RunAsync(query, 50, default);
            Assert.Equal(QueryRunOutcome.Done, run.Outcome);
            Assert.False(run.Truncated);
            var expected = Expected(query);
            Assert.True(expected.SequenceEqual(run.Results.Select(a => a.Name)), $"{name} {order}: expected [{string.Join(", ", expected)}], got [{string.Join(", ", run.Results.Select(a => a.Name))}]");
        }
    }

    [Fact]
    public void The_reference_cases_are_not_all_empty_or_all_full()
    {
        var counts = Queries.Select(row => Expected(Query((string)row[1], "")).Count).ToList();
        Assert.All(counts, c => Assert.InRange(c, 0, Artists.Count - 1));
        Assert.True(counts.Count(c => c > 0) >= counts.Count - 3, "nearly every case should find something");
        Assert.Equal(["The Fall"], Expected(Query((string)Queries.Single(r => (string)r[0] == "drummer later in jazz (example)")[1], "")));
    }

    [Fact]
    public async Task The_cap_cuts_and_says_so()
    {
        var run = await Executor().RunAsync(Query("""{"field":"kind","op":"eq","value":"group"}""", ""), 3, default);
        Assert.Equal(["The Fall", "New Order", "Joy Division"], run.Results.Select(a => a.Name));
        Assert.True(run.Truncated);
        Assert.False((await Executor().RunAsync(Query("""{"field":"kind","op":"eq","value":"orchestra"}""", ""), 1, default)).Truncated);
    }

    [Fact]
    public async Task Text_values_stay_values()
    {
        var run = await Executor().RunAsync(Query("""{"field":"name","op":"eq","value":"x' OR '1'='1"}""", ""), 50, default);
        Assert.Empty(run.Results);
        Assert.Empty((await Executor().RunAsync(Query("""{"field":"name","op":"contains","value":"_"}""", ""), 50, default)).Results);
    }

    [Fact]
    public async Task A_query_past_the_time_out_reports_timed_out_and_nothing_else()
    {
        await using var blocker = await db.Services.GetRequiredService<NpgsqlDataSource>().OpenConnectionAsync();
        await using var tx = await blocker.BeginTransactionAsync();
        await using (var lockTable = new NpgsqlCommand("LOCK TABLE catalog.artist IN ACCESS EXCLUSIVE MODE", blocker, tx)) await lockTable.ExecuteNonQueryAsync();
        var executor = new PostgresQueryExecutor(db.Services.GetRequiredService<NpgsqlDataSource>(), new PostgresGraphReadModel(db.Services.GetRequiredService<NpgsqlDataSource>()),
            new QueryOptions(TimeoutMs: 200));
        var run = await executor.RunAsync(Query("""{"field":"kind","op":"eq","value":"group"}""", ""), 50, default);
        Assert.Equal(QueryRunOutcome.TimedOut, run.Outcome);
        Assert.Empty(run.Results);
        await tx.RollbackAsync();
    }

    [Fact]
    public async Task Past_the_concurrency_limit_a_query_is_busy_and_runs_nothing()
    {
        var source = db.Services.GetRequiredService<NpgsqlDataSource>();
        await using var blocker = await source.OpenConnectionAsync();
        await using var tx = await blocker.BeginTransactionAsync();
        await using (var lockTable = new NpgsqlCommand("LOCK TABLE catalog.artist IN ACCESS EXCLUSIVE MODE", blocker, tx)) await lockTable.ExecuteNonQueryAsync();
        using var executor = new PostgresQueryExecutor(source, new PostgresGraphReadModel(source), new QueryOptions(TimeoutMs: 2000, MaxConcurrent: 1));
        var query = Query("""{"field":"kind","op":"eq","value":"group"}""", "");
        var first = executor.RunAsync(query, 50, default);
        var second = await executor.RunAsync(query, 50, default);
        Assert.Equal((QueryRunOutcome.Busy, 0), (second.Outcome, second.Results.Count));
        await tx.RollbackAsync();
        Assert.Equal(QueryRunOutcome.Done, (await first).Outcome);
        Assert.Equal(QueryRunOutcome.Done, (await executor.RunAsync(query, 50, default)).Outcome);
    }

    [Fact]
    public void The_builder_refuses_what_the_validator_refuses()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => QuerySql.Build(Query("""{"field":"kind","op":"eq","value":"group"}""", ""), 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => QuerySql.Build(new InterpretedQuery(new QueryFieldPredicate(QueryField.Label, QueryOp.Eq, new QueryText("x")), [], 5), 5));
        Assert.Throws<ArgumentOutOfRangeException>(() => QuerySql.Build(new InterpretedQuery(new QueryFieldPredicate(QueryField.Kind, QueryOp.Contains, new QueryText("x")), [], 5), 5));
        Assert.Throws<ArgumentOutOfRangeException>(() => QuerySql.Build(new InterpretedQuery(new QueryFieldPredicate(QueryField.Genre, QueryOp.Eq, new QueryYear(1990)), [], 5), 5));
        Assert.Throws<ArgumentOutOfRangeException>(() => QuerySql.Build(new InterpretedQuery(new QueryFieldPredicate(QueryField.BeginYear, QueryOp.In, new QueryYear(1990)), [], 5), 5));
        Assert.Equal("Orchestra", QuerySql.StoredKind("ORCHESTRA"));
    }

    private PostgresQueryExecutor Executor()
    {
        var source = db.Services.GetRequiredService<NpgsqlDataSource>();
        return new PostgresQueryExecutor(source, new PostgresGraphReadModel(source), new QueryOptions());
    }

    private static InterpretedQuery Query(string where, string order) =>
        QueryReader.Read($$"""{"schemaVersion":"1.0","find":"artist","where":{{where}}{{order}}}""").Query ?? throw new InvalidOperationException(where);

    private static Guid Id(int n) => Guid.Parse($"0000{n:D4}-0000-4000-8000-000000000000");

    // The reference: rule query-execute-v1 written out over the in-memory catalogue.
    private static List<string> Expected(InterpretedQuery query)
    {
        IEnumerable<A> found = Artists.Where(a => Holds(query.Where, a, null));
        IOrderedEnumerable<A>? ordered = null;
        foreach (var o in query.OrderBy)
        {
            Func<A, object?> key = o.Field switch
            {
                QueryOrderField.Name => a => a.Name.ToLowerInvariant(),
                QueryOrderField.BeginYear => a => a.Begin,
                _ => a => a.Prominence,
            };
            var comparer = o.Field == QueryOrderField.BeginYear ? (IComparer<object?>)new NullsLast(o.Descending) : Comparer<object?>.Default;
            ordered = ordered is null
                ? (o.Descending && o.Field != QueryOrderField.BeginYear ? found.OrderByDescending(key, comparer) : found.OrderBy(key, comparer))
                : (o.Descending && o.Field != QueryOrderField.BeginYear ? ordered.ThenByDescending(key, comparer) : ordered.ThenBy(key, comparer));
        }

        ordered = ordered is null ? found.OrderByDescending(a => a.Prominence) : ordered.ThenByDescending(a => a.Prominence);
        return [.. ordered.ThenBy(a => Id(a.N).ToString(), StringComparer.Ordinal).Select(a => a.Name)];
    }

    private static bool Holds(QueryCondition c, A a, R? parent) => c switch
    {
        QueryAll all => all.Items.All(i => Holds(i, a, parent)),
        QueryAny any => any.Items.Any(i => Holds(i, a, parent)),
        QueryNot not => !Holds(not.Inner, a, parent),
        QueryFieldPredicate f => Field(f, a),
        QueryRelationPredicate r => Relations.Any(rel => Matches(r, rel, a, parent)),
        _ => throw new ArgumentOutOfRangeException(nameof(c)),
    };

    private static bool Matches(QueryRelationPredicate p, R rel, A a, R? parent)
    {
        var self = p.Direction == QueryDirection.Outgoing ? rel.From : rel.To;
        if (self != a.N || rel.Type != p.Type.WireName()) return false;
        var other = Artists.Single(x => x.N == (p.Direction == QueryDirection.Outgoing ? rel.To : rel.From));
        if (p.Role is not null && (rel.Role is null || !rel.Role.Contains(p.Role, StringComparison.OrdinalIgnoreCase))) return false;
        if (p.TargetKind == QueryTargetKind.Person && other.Kind != "Person") return false;
        if (p.TargetKind == QueryTargetKind.Group && other.Kind is not ("Group" or "Orchestra" or "Choir")) return false;
        if (p.Timing is { } t && parent is not null && !Timed(t, rel, parent)) return false;
        return p.Where is null || Holds(p.Where, other, rel);
    }

    private static bool Timed(QueryTiming t, R r, R parent) => t switch
    {
        QueryTiming.After => r.Begin is { } b && (parent.End ?? parent.Begin) is { } pe && b > pe,
        QueryTiming.Before => (r.End ?? r.Begin) is { } e && parent.Begin is { } pb && e < pb,
        _ => r.Begin is { } rb && parent.Begin is { } pb2 && rb <= (parent.End ?? 9999) && (r.End ?? 9999) >= pb2,
    };

    private static bool Field(QueryFieldPredicate f, A a)
    {
        bool Text(string? actual, Func<string, string> stored) => actual is not null && (f.Op, f.Value) switch
        {
            (QueryOp.Eq, QueryText t) => actual == stored(t.Value),
            (QueryOp.Neq, QueryText t) => actual != stored(t.Value),
            (QueryOp.In, QueryTexts ts) => ts.Values.Select(stored).Contains(actual),
            _ => throw new ArgumentOutOfRangeException(nameof(f)),
        };
        bool Year(int? actual) => actual is { } y && (f.Op, f.Value) switch
        {
            (QueryOp.Eq, QueryYear v) => y == v.Value,
            (QueryOp.Neq, QueryYear v) => y != v.Value,
            (QueryOp.Gte, QueryYear v) => y >= v.Value,
            (QueryOp.Lte, QueryYear v) => y <= v.Value,
            (QueryOp.Between, QueryYearRange r) => y >= r.From && y <= r.To,
            _ => throw new ArgumentOutOfRangeException(nameof(f)),
        };
        IReadOnlyList<string> genres = f.Value switch { QueryTexts gs => gs.Values, QueryText g => [g.Value], _ => [] };
        return f.Field switch
        {
            QueryField.Kind => Text(a.Kind, QuerySql.StoredKind),
            QueryField.Country => Text(a.Country, v => v.ToUpperInvariant()),
            QueryField.GenreFamily => Text(a.Family, v => QueryRules.Family(v)!.Value.ToString()),
            QueryField.Genre => (f.Op == QueryOp.Neq) != a.Genres.Any(g => genres.Any(v => string.Equals(g, v, StringComparison.OrdinalIgnoreCase))),
            QueryField.Name => f.Op == QueryOp.Contains
                ? a.Name.Contains(((QueryText)f.Value).Value, StringComparison.OrdinalIgnoreCase)
                : string.Equals(a.Name, ((QueryText)f.Value).Value, StringComparison.OrdinalIgnoreCase),
            QueryField.BeginYear => Year(a.Begin),
            QueryField.EndYear => Year(a.End),
            _ => throw new ArgumentOutOfRangeException(nameof(f)),
        };
    }

    private async Task SeedAsync()
    {
        await using var connection = await db.Services.GetRequiredService<NpgsqlDataSource>().OpenConnectionAsync();
        await using (var clear = new NpgsqlCommand("TRUNCATE catalog.artist, catalog.relation, catalog.artist_genre", connection)) await clear.ExecuteNonQueryAsync();
        foreach (var a in Artists)
        {
            await using var insert = new NpgsqlCommand("""
                INSERT INTO catalog.artist (mbid, kind, name, sort_name, country_code, begin_year, end_year, ended, primary_genre_family, prominence, prominence_version, import_run_id)
                VALUES (@id, @kind, @name, @name, @country, @begin, @end, @ended, @family, @prominence, 'test', @run)
                """, connection);
            insert.Parameters.AddWithValue("id", Id(a.N));
            insert.Parameters.AddWithValue("kind", a.Kind);
            insert.Parameters.AddWithValue("name", a.Name);
            insert.Parameters.AddWithValue("country", (object?)a.Country ?? DBNull.Value);
            insert.Parameters.AddWithValue("begin", a.Begin is { } b ? (short)b : DBNull.Value);
            insert.Parameters.AddWithValue("end", a.End is { } e ? (short)e : DBNull.Value);
            insert.Parameters.AddWithValue("ended", a.End is not null);
            insert.Parameters.AddWithValue("family", (object?)a.Family ?? DBNull.Value);
            insert.Parameters.AddWithValue("prominence", a.Prominence);
            insert.Parameters.AddWithValue("run", Run);
            await insert.ExecuteNonQueryAsync();
            foreach (var g in a.Genres)
            {
                await using var genre = new NpgsqlCommand("INSERT INTO catalog.artist_genre (artist_mbid, genre, family, votes, license) VALUES (@id, @g, 'Other', 1, 'CC-BY-NC-SA-3.0')", connection);
                genre.Parameters.AddWithValue("id", Id(a.N));
                genre.Parameters.AddWithValue("g", g);
                await genre.ExecuteNonQueryAsync();
            }
        }

        foreach (var r in Relations)
        {
            await using var insert = new NpgsqlCommand("""
                INSERT INTO catalog.relation (id, type, role, from_kind, from_id, to_kind, to_id, begin_year, end_year, ended, source, source_record_id, license, confidence, import_run_id)
                VALUES (@id, @type, @role, 'Artist', @from, 'Artist', @to, @begin, @end, @ended, 'musicbrainz', @rec, 'CC0-1.0', 1, @run)
                """, connection);
            insert.Parameters.AddWithValue("id", Id(100 + r.N));
            insert.Parameters.AddWithValue("type", r.Type);
            insert.Parameters.AddWithValue("role", (object?)r.Role ?? DBNull.Value);
            insert.Parameters.AddWithValue("from", Id(r.From));
            insert.Parameters.AddWithValue("to", Id(r.To));
            insert.Parameters.AddWithValue("begin", r.Begin is { } b ? (short)b : DBNull.Value);
            insert.Parameters.AddWithValue("end", r.End is { } e ? (short)e : DBNull.Value);
            insert.Parameters.AddWithValue("ended", r.End is not null);
            insert.Parameters.AddWithValue("rec", "q" + r.N);
            insert.Parameters.AddWithValue("run", Run);
            await insert.ExecuteNonQueryAsync();
        }
    }

    private sealed record A(int N, string Kind, string Name, string? Country, int? Begin, int? End, string? Family, double Prominence, string[] Genres);

    private sealed record R(int N, string Type, string? Role, int From, int To, int? Begin, int? End);

    private sealed class NullsLast(bool descending) : IComparer<object?>
    {
        public int Compare(object? x, object? y) => (x, y) switch
        {
            (null, null) => 0,
            (null, _) => 1,
            (_, null) => -1,
            _ => descending ? Comparer<object?>.Default.Compare(y, x) : Comparer<object?>.Default.Compare(x, y),
        };
    }
}
