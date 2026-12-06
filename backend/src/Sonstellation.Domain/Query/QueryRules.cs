using System.Text.RegularExpressions;
using Sonstellation.Domain.Catalog;

namespace Sonstellation.Domain.Query;

/// <summary>
/// Rule <c>query-validate-v1</c> (FR-080, AI-04): the semantic checks after <see cref="QueryReader"/> — what the schema cannot say. Relation
/// nesting at most <see cref="MaxRelationDepth"/>, at most <see cref="MaxPredicates"/> predicates and <see cref="MaxDepth"/> levels in all;
/// every value fits its field and operator; <c>timing</c> only inside another relation; a role only on member_of and credit; no label
/// (no data yet, FR-021). Only a query without errors runs. Critical tier: MC/DC tests and mutation testing.
/// </summary>
public static partial class QueryRules
{
    public const string RuleVersion = "query-validate-v1";

    public const int MaxRelationDepth = 3;
    public const int MaxPredicates = 16;
    public const int MaxDepth = 6;
    public const int MinContainsLength = 2;

    public static IReadOnlyList<string> Validate(InterpretedQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);
        var state = new State();
        Check(query.Where, "where", state, relationDepth: 0, depth: 1, insideRelation: false);
        if (state.Predicates > MaxPredicates) state.Errors.Add($"where: at most {MaxPredicates} conditions (found {state.Predicates})");
        if (query.OrderBy.Select(o => o.Field).Distinct().Count() != query.OrderBy.Count) state.Errors.Add("orderBy: each field once");
        return QueryReader.Capped(state.Errors);
    }

    /// <summary>Genre family names accepted by a <c>genreFamily</c> predicate: the enum's names, compared without case.</summary>
    public static GenreFamily? Family(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return Enum.GetValues<GenreFamily>().Where(f => string.Equals(f.ToString(), value, StringComparison.OrdinalIgnoreCase))
            .Select(f => (GenreFamily?)f).FirstOrDefault();
    }

    public static bool IsCountry(string value) => CountryPattern().IsMatch(value);

    public static bool IsArtistKind(string value) => QueryNames.ArtistKinds.Contains(value.ToLowerInvariant());

    private static void Check(QueryCondition condition, string path, State state, int relationDepth, int depth, bool insideRelation)
    {
        if (depth > MaxDepth)
        {
            state.Errors.Add($"{path}: nested more than {MaxDepth} levels");
            return;
        }

        switch (condition)
        {
            case QueryAll all:
                for (var i = 0; i < all.Items.Count; i++) Check(all.Items[i], $"{path}.all[{i}]", state, relationDepth, depth + 1, insideRelation);
                break;
            case QueryAny any:
                for (var i = 0; i < any.Items.Count; i++) Check(any.Items[i], $"{path}.any[{i}]", state, relationDepth, depth + 1, insideRelation);
                break;
            case QueryNot not:
                Check(not.Inner, path + ".not", state, relationDepth, depth + 1, insideRelation);
                break;
            case QueryFieldPredicate field:
                state.Predicates++;
                CheckField(field, path, state.Errors);
                break;
            case QueryRelationPredicate relation:
                state.Predicates++;
                if (relationDepth + 1 > MaxRelationDepth) state.Errors.Add($"{path}: relations nested more than {MaxRelationDepth} deep");
                if (relation.Timing is not null && !insideRelation) state.Errors.Add($"{path}.relation.timing: only inside another relation");
                if (relation.Role is not null && relation.Type is not (RelationType.MemberOf or RelationType.Credit))
                    state.Errors.Add($"{path}.relation.role: only for member_of and credit");
                if (relation.Where is not null && relationDepth + 1 <= MaxRelationDepth)
                    Check(relation.Where, path + ".target.where", state, relationDepth + 1, depth + 1, insideRelation: true);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(condition));
        }
    }

    private static void CheckField(QueryFieldPredicate p, string path, List<string> errors)
    {
        var name = QueryNames.Of(p.Field);
        switch (p.Field)
        {
            case QueryField.Label:
                errors.Add($"{path}: {name} has no data yet");
                return;
            case QueryField.Name:
                if (p.Op is not (QueryOp.Eq or QueryOp.Contains) || p.Value is not QueryText text)
                    errors.Add($"{path}: {name} takes eq or contains with one text");
                else if (p.Op == QueryOp.Contains && text.Value.Length < MinContainsLength)
                    errors.Add($"{path}.value: at least {MinContainsLength} characters for contains");
                return;
            case QueryField.BeginYear or QueryField.EndYear:
                var fits = p.Op switch
                {
                    QueryOp.Eq or QueryOp.Neq or QueryOp.Gte or QueryOp.Lte => p.Value is QueryYear,
                    QueryOp.Between => p.Value is QueryYearRange r && r.From <= r.To,
                    _ => false,
                };
                if (!fits) errors.Add($"{path}: {name} takes eq, neq, gte or lte with a year, or between with [from, to] where from ≤ to");
                return;
            default:
                var values = (p.Op, p.Value) switch
                {
                    (QueryOp.Eq or QueryOp.Neq, QueryText t) => [t.Value],
                    (QueryOp.In, QueryTexts ts) => ts.Values,
                    _ => (IReadOnlyList<string>?)null,
                };
                if (values is null)
                {
                    errors.Add($"{path}: {name} takes eq or neq with one text, or in with a list");
                    return;
                }

                Func<string, bool>? known = p.Field switch
                {
                    QueryField.Kind => IsArtistKind,
                    QueryField.Country => IsCountry,
                    QueryField.GenreFamily => v => Family(v) is not null,
                    _ => null,
                };
                if (known is not null && values.FirstOrDefault(v => !known(v)) is { } bad)
                {
                    errors.Add($"{path}.value: \"{bad}\" is not a known {name}");
                }

                return;
        }
    }

    [GeneratedRegex("^[A-Za-z]{2}$")]
    private static partial Regex CountryPattern();

    private sealed class State
    {
        public List<string> Errors { get; } = [];

        public int Predicates { get; set; }
    }
}
