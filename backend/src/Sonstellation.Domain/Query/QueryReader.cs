using System.Globalization;
using System.Text.Json;
using Sonstellation.Domain.Catalog;

namespace Sonstellation.Domain.Query;

/// <summary>The outcome of reading a query: the query, or every error found (path + message), never both.</summary>
public sealed record QueryReadResult(InterpretedQuery? Query, IReadOnlyList<string> Errors)
{
    public bool IsValid => Query is not null;
}

/// <summary>
/// Rule <c>query-schema-v1</c> (AI-04): reads JSON in the shape of contracts/query-schema.json 1.0 — strictly: unknown properties, wrong
/// types, unknown enum values and out-of-range sizes are errors, and nothing is guessed. A model's output or an edited query passes this
/// and <see cref="QueryRules.Validate"/> before anything runs. Errors name the JSON path (<c>where.all[1].value</c>).
/// </summary>
public static class QueryReader
{
    public const string RuleVersion = "query-schema-v1";

    public const int MaxListItems = 8;
    public const int MaxTextLength = 100;
    public const int MaxValues = 20;
    public const int MaxRoleLength = 50;
    public const int MinYear = 1000;
    public const int MaxYear = 2100;
    public const int MaxLimit = 100;
    public const int MaxOrderBy = 2;

    /// <summary>JSON nesting beyond this is refused before reading it (the validator's own limits are far lower).</summary>
    public const int MaxJsonDepth = 32;

    /// <summary>At most this many errors are reported; the rest are counted (security review 3.7, M1: no amplification).</summary>
    public const int MaxErrors = 20;

    public static QueryReadResult Read(string json)
    {
        // Stryker disable once Statement : JsonDocument.Parse throws the same ArgumentNullException for null.
        ArgumentNullException.ThrowIfNull(json);
        try
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = MaxJsonDepth });
            return Read(doc.RootElement);
        }
        catch (JsonException)
        {
            return new QueryReadResult(null, ["$: not valid JSON"]);
        }
    }

    public static QueryReadResult Read(JsonElement root)
    {
        var errors = new List<string>();
        InterpretedQuery? query;
        try
        {
            // Every way of failing adds an error, so a query comes back exactly when there are none.
            query = ReadQuery(root, errors);
        }
        catch (InvalidOperationException)
        {
            // A string with a lone surrogate escape parses but cannot be read as text (security review 3.7, L1).
            return new QueryReadResult(null, ["$: text that is not valid Unicode"]);
        }

        return errors.Count == 0 ? new QueryReadResult(query, []) : new QueryReadResult(null, Capped(errors));
    }

    /// <summary>The first <see cref="MaxErrors"/> errors and, when there were more, how many were left out.</summary>
    public static IReadOnlyList<string> Capped(IReadOnlyList<string> errors)
    {
        ArgumentNullException.ThrowIfNull(errors);
        return errors.Count <= MaxErrors ? errors : [.. errors.Take(MaxErrors), $"… and {errors.Count - MaxErrors} more"];
    }

    private static InterpretedQuery? ReadQuery(JsonElement e, List<string> errors)
    {
        if (!Object(e, "$", ["schemaVersion", "find", "where", "orderBy", "limit"], ["schemaVersion", "find", "where"], errors)) return null;
        // Object() has checked that the required properties are there.
        var version = e.GetProperty("schemaVersion");
        if (!(version.ValueKind == JsonValueKind.String && version.GetString() == InterpretedQuery.SchemaVersion))
            errors.Add("schemaVersion: must be \"1.0\"");
        var find = e.GetProperty("find");
        if (!(find.ValueKind == JsonValueKind.String && find.GetString() == "artist"))
            errors.Add("find: must be \"artist\"");
        var where = ReadCondition(e.GetProperty("where"), "where", errors);

        var order = new List<QueryOrder>();
        if (e.TryGetProperty("orderBy", out var orderBy))
        {
            if (List(orderBy, "orderBy", 0, MaxOrderBy, errors))
            {
                var i = 0;
                foreach (var item in orderBy.EnumerateArray())
                {
                    var path = $"orderBy[{i++}]";
                    if (!Object(item, path, ["field", "direction"], ["field", "direction"], errors)) continue;
                    var field = Enum(item.GetProperty("field"), path + ".field", QueryNames.OrderFields, QueryNames.Of, errors);
                    var direction = Enum(item.GetProperty("direction"), path + ".direction", ["asc", "desc"], s => s, errors);
                    if (field is { } f && direction is not null) order.Add(new QueryOrder(f, direction == "desc"));
                }
            }
        }

        var limit = InterpretedQuery.DefaultLimit;
        if (e.TryGetProperty("limit", out var l))
        {
            if (l.ValueKind == JsonValueKind.Number && l.TryGetInt32(out var n) && n is >= 1 and <= MaxLimit) limit = n;
            else errors.Add($"limit: an integer from 1 to {MaxLimit}");
        }

        return new InterpretedQuery(where!, order, limit);
    }

    private static QueryCondition? ReadCondition(JsonElement e, string path, List<string> errors)
    {
        if (e.ValueKind != JsonValueKind.Object)
        {
            errors.Add($"{path}: must be an object");
            return null;
        }

        if (e.TryGetProperty("all", out _)) return ReadList(e, path, "all", errors) is { } all ? new QueryAll(all) : null;
        if (e.TryGetProperty("any", out _)) return ReadList(e, path, "any", errors) is { } any ? new QueryAny(any) : null;
        if (e.TryGetProperty("not", out _))
        {
            // Only for its unknown-property errors: e is an object that has "not".
            Object(e, path, ["not"], ["not"], errors);
            return ReadCondition(e.GetProperty("not"), path + ".not", errors) is { } inner ? new QueryNot(inner) : null;
        }

        if (e.TryGetProperty("relation", out _)) return ReadRelation(e, path, errors);
        if (e.TryGetProperty("field", out _)) return ReadField(e, path, errors);
        errors.Add($"{path}: must be one of all, any, not, a field predicate or a relation predicate");
        return null;
    }

    private static List<QueryCondition>? ReadList(JsonElement e, string path, string name, List<string> errors)
    {
        // Only for its unknown-property errors: the caller found e to be an object that has the list.
        Object(e, path, [name], [name], errors);
        var array = e.GetProperty(name);
        if (!List(array, $"{path}.{name}", 1, MaxListItems, errors)) return null;
        var items = new List<QueryCondition>();
        var i = 0;
        foreach (var item in array.EnumerateArray())
        {
            if (ReadCondition(item, $"{path}.{name}[{i++}]", errors) is { } c) items.Add(c);
        }

        return items;
    }

    private static QueryFieldPredicate? ReadField(JsonElement e, string path, List<string> errors)
    {
        if (!Object(e, path, ["field", "op", "value"], ["field", "op", "value"], errors)) return null;
        var field = Enum(e.GetProperty("field"), path + ".field", QueryNames.Fields, QueryNames.Of, errors);
        var op = Enum(e.GetProperty("op"), path + ".op", QueryNames.Ops, QueryNames.Of, errors);
        var value = ReadValue(e.GetProperty("value"), path + ".value", errors);
        return field is { } f && op is { } o && value is not null ? new QueryFieldPredicate(f, o, value) : null;
    }

    private static QueryValue? ReadValue(JsonElement e, string path, List<string> errors)
    {
        switch (e.ValueKind)
        {
            case JsonValueKind.String:
                return Text(e, path, errors) is { } s ? new QueryText(s) : null;
            case JsonValueKind.Number:
                return Year(e, path, errors) is { } y ? new QueryYear(y) : null;
            case JsonValueKind.Array when e.GetArrayLength() > 0 && e[0].ValueKind == JsonValueKind.Number:
                if (e.GetArrayLength() != 2)
                {
                    errors.Add($"{path}: a year range is exactly [from, to]");
                    return null;
                }

                var from = Year(e[0], path + "[0]", errors);
                var to = Year(e[1], path + "[1]", errors);
                return from is { } a && to is { } b ? new QueryYearRange(a, b) : null;
            case JsonValueKind.Array:
                if (!List(e, path, 1, MaxValues, errors)) return null;
                var texts = new List<string>();
                var i = 0;
                foreach (var item in e.EnumerateArray())
                {
                    if (Text(item, $"{path}[{i++}]", errors) is { } t) texts.Add(t);
                }

                return new QueryTexts(texts);
            default:
                errors.Add($"{path}: a string, a year, a list of strings or [from, to] years");
                return null;
        }
    }

    private static QueryRelationPredicate? ReadRelation(JsonElement e, string path, List<string> errors)
    {
        if (!Object(e, path, ["relation", "target"], ["relation", "target"], errors)) return null;
        var r = e.GetProperty("relation");
        var rp = path + ".relation";
        if (!Object(r, rp, ["type", "direction", "role", "timing"], ["type", "direction"], errors)) return null;
        var type = Enum(r.GetProperty("type"), rp + ".type", System.Enum.GetValues<RelationType>(), t => t.WireName(), errors);
        var direction = Enum(r.GetProperty("direction"), rp + ".direction", QueryNames.Directions, QueryNames.Of, errors);
        string? role = null;
        if (r.TryGetProperty("role", out var ro))
        {
            role = Text(ro, rp + ".role", errors, MaxRoleLength);
            if (role is null) return null;
        }

        QueryTiming? timing = null;
        if (r.TryGetProperty("timing", out var ti))
        {
            timing = Enum(ti, rp + ".timing", QueryNames.Timings, QueryNames.Of, errors);
            if (timing is null) return null;
        }

        var t = e.GetProperty("target");
        var tp = path + ".target";
        if (!Object(t, tp, ["kind", "where"], [], errors)) return null;
        var kind = QueryTargetKind.Any;
        if (t.TryGetProperty("kind", out var k))
        {
            if (Enum(k, tp + ".kind", QueryNames.TargetKinds, QueryNames.Of, errors) is { } parsed) kind = parsed;
            else return null;
        }

        QueryCondition? where = null;
        if (t.TryGetProperty("where", out var w))
        {
            where = ReadCondition(w, tp + ".where", errors);
            if (where is null) return null;
        }

        return type is { } ty && direction is { } d ? new QueryRelationPredicate(ty, d, role, timing, kind, where) : null;
    }

    private static bool Object(JsonElement e, string path, string[] allowed, string[] required, List<string> errors)
    {
        if (e.ValueKind != JsonValueKind.Object)
        {
            errors.Add($"{path}: must be an object");
            return false;
        }

        // An unknown property is an error, but the known ones are still read so every error is reported at once.
        foreach (var p in e.EnumerateObject())
        {
            if (Array.IndexOf(allowed, p.Name) < 0) errors.Add($"{path}: unknown property \"{Clip(p.Name)}\"");
        }

        var ok = true;

        foreach (var name in required)
        {
            if (!e.TryGetProperty(name, out _))
            {
                errors.Add($"{path}.{name}: required");
                ok = false;
            }
        }

        return ok;
    }

    private static bool List(JsonElement e, string path, int min, int max, List<string> errors)
    {
        if (e.ValueKind == JsonValueKind.Array && e.GetArrayLength() >= min && e.GetArrayLength() <= max) return true;
        errors.Add($"{path}: a list of {min} to {max} items");
        return false;
    }

    private static string? Text(JsonElement e, string path, List<string> errors, int max = MaxTextLength)
    {
        if (e.ValueKind == JsonValueKind.String && e.GetString() is { } s && s.Trim().Length > 0 && s.Length <= max) return s.Trim();
        errors.Add($"{path}: a text of 1 to {max} characters");
        return null;
    }

    private static int? Year(JsonElement e, string path, List<string> errors)
    {
        if (e.ValueKind == JsonValueKind.Number && e.TryGetInt32(out var y) && y is >= MinYear and <= MaxYear) return y;
        errors.Add($"{path}: a year from {MinYear} to {MaxYear}");
        return null;
    }

    private static T? Enum<T>(JsonElement e, string path, IReadOnlyList<T> values, Func<T, string> name, List<string> errors)
        where T : struct
    {
        if (e.ValueKind == JsonValueKind.String)
        {
            foreach (var v in values)
            {
                if (name(v) == e.GetString()) return v;
            }
        }

        errors.Add($"{path}: one of {string.Join(", ", values.Select(name))}");
        return null;
    }

    private static string? Enum(JsonElement e, string path, string[] values, Func<string, string> name, List<string> errors)
    {
        if (e.ValueKind == JsonValueKind.String && e.GetString() is { } text && Array.IndexOf(values, text) >= 0) return text;
        return Fail(errors, $"{path}: one of {string.Join(", ", values.Select(name))}");
    }

    private static string? Fail(List<string> errors, string message)
    {
        errors.Add(message);
        return null;
    }

    private static string Clip(string text) => text.Length <= 40 ? text : string.Create(CultureInfo.InvariantCulture, $"{text[..40]}…");
}
