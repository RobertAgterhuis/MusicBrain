using Sonstellation.Domain.Catalog;

namespace Sonstellation.Domain.Query;

/// <summary>FR-080 / AI-04: the fields an interpreted query may test (contracts/query-schema.json, <c>fieldPredicate.field</c>).</summary>
public enum QueryField
{
    Kind,
    Name,
    Country,
    GenreFamily,
    Genre,
    BeginYear,
    EndYear,
    Label,
}

public enum QueryOp
{
    Eq,
    Neq,
    In,
    Contains,
    Gte,
    Lte,
    Between,
}

/// <summary>Outgoing: the current artist is the relation's <c>from</c> (a person is member_of a group); incoming: it is the <c>to</c>.</summary>
public enum QueryDirection
{
    Outgoing,
    Incoming,
}

/// <summary>Ordering of a nested relation against the relation it is nested in (its parent).</summary>
public enum QueryTiming
{
    After,
    Before,
    Overlapping,
}

public enum QueryTargetKind
{
    Person,
    Group,
    Any,
}

public enum QueryOrderField
{
    Prominence,
    Name,
    BeginYear,
}

/// <summary>A node of the condition tree.</summary>
public abstract record QueryCondition;

public sealed record QueryAll(IReadOnlyList<QueryCondition> Items) : QueryCondition;

public sealed record QueryAny(IReadOnlyList<QueryCondition> Items) : QueryCondition;

public sealed record QueryNot(QueryCondition Inner) : QueryCondition;

public sealed record QueryFieldPredicate(QueryField Field, QueryOp Op, QueryValue Value) : QueryCondition;

/// <summary>There is a relation of <paramref name="Type"/> whose other end matches the target kind and <paramref name="Where"/>.</summary>
public sealed record QueryRelationPredicate(
    RelationType Type,
    QueryDirection Direction,
    string? Role,
    QueryTiming? Timing,
    QueryTargetKind TargetKind,
    QueryCondition? Where) : QueryCondition;

/// <summary>The value of a field predicate; the validator checks it fits the field and operator.</summary>
public abstract record QueryValue;

public sealed record QueryText(string Value) : QueryValue;

public sealed record QueryTexts(IReadOnlyList<string> Values) : QueryValue;

public sealed record QueryYear(int Value) : QueryValue;

public sealed record QueryYearRange(int From, int To) : QueryValue;

public sealed record QueryOrder(QueryOrderField Field, bool Descending);

/// <summary>A query in the shape of contracts/query-schema.json 1.0 (<c>find</c> is always <c>artist</c>).</summary>
public sealed record InterpretedQuery(QueryCondition Where, IReadOnlyList<QueryOrder> OrderBy, int Limit)
{
    public const string SchemaVersion = "1.0";

    public const int DefaultLimit = 25;
}

/// <summary>Wire names, as contracts/query-schema.json spells them.</summary>
public static class QueryNames
{
    public static string Of(QueryField field) => field switch
    {
        QueryField.Kind => "kind",
        QueryField.Name => "name",
        QueryField.Country => "country",
        QueryField.GenreFamily => "genreFamily",
        QueryField.Genre => "genre",
        QueryField.BeginYear => "beginYear",
        QueryField.EndYear => "endYear",
        QueryField.Label => "label",
        _ => throw new ArgumentOutOfRangeException(nameof(field)),
    };

    public static string Of(QueryOp op) => op switch
    {
        QueryOp.Eq => "eq",
        QueryOp.Neq => "neq",
        QueryOp.In => "in",
        QueryOp.Contains => "contains",
        QueryOp.Gte => "gte",
        QueryOp.Lte => "lte",
        QueryOp.Between => "between",
        _ => throw new ArgumentOutOfRangeException(nameof(op)),
    };

    public static string Of(QueryOrderField field) => field switch
    {
        QueryOrderField.Prominence => "prominence",
        QueryOrderField.Name => "name",
        QueryOrderField.BeginYear => "beginYear",
        _ => throw new ArgumentOutOfRangeException(nameof(field)),
    };

    public static string Of(QueryDirection direction) => direction == QueryDirection.Outgoing ? "outgoing" : "incoming";

    public static string Of(QueryTiming timing) => timing switch
    {
        QueryTiming.After => "after",
        QueryTiming.Before => "before",
        QueryTiming.Overlapping => "overlapping",
        _ => throw new ArgumentOutOfRangeException(nameof(timing)),
    };

    public static string Of(QueryTargetKind kind) => kind switch
    {
        QueryTargetKind.Any => "any",
        QueryTargetKind.Person => "person",
        QueryTargetKind.Group => "group",
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    public static readonly IReadOnlyList<QueryField> Fields = Enum.GetValues<QueryField>();
    public static readonly IReadOnlyList<QueryOp> Ops = Enum.GetValues<QueryOp>();
    public static readonly IReadOnlyList<QueryOrderField> OrderFields = Enum.GetValues<QueryOrderField>();
    public static readonly IReadOnlyList<QueryDirection> Directions = Enum.GetValues<QueryDirection>();
    public static readonly IReadOnlyList<QueryTiming> Timings = Enum.GetValues<QueryTiming>();
    public static readonly IReadOnlyList<QueryTargetKind> TargetKinds = Enum.GetValues<QueryTargetKind>();

    /// <summary>Artist kinds a <c>kind</c> predicate may name (lower case, as MusicBrainz's types).</summary>
    public static readonly IReadOnlyList<string> ArtistKinds = ["person", "group", "orchestra", "choir", "character", "other"];
}
