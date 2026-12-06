using System.Text;
using System.Text.Json;
using Sonstellation.Domain.Catalog;

namespace Sonstellation.Domain.Query;

/// <summary>
/// The canonical JSON of a query (contracts/query-schema.json 1.0): fixed property order, no defaults left out except an empty
/// <c>orderBy</c>. Reading it back gives the same query; the API answers with it so the web tier can show and edit it.
/// </summary>
public static class QueryWriter
{
    public static string Write(InterpretedQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);
        using var buffer = new MemoryStream();
        using (var w = new Utf8JsonWriter(buffer))
        {
            w.WriteStartObject();
            w.WriteString("schemaVersion", InterpretedQuery.SchemaVersion);
            w.WriteString("find", "artist");
            w.WritePropertyName("where");
            Condition(w, query.Where);
            if (query.OrderBy.Count > 0)
            {
                w.WriteStartArray("orderBy");
                foreach (var o in query.OrderBy)
                {
                    w.WriteStartObject();
                    w.WriteString("field", QueryNames.Of(o.Field));
                    w.WriteString("direction", o.Descending ? "desc" : "asc");
                    w.WriteEndObject();
                }

                w.WriteEndArray();
            }

            w.WriteNumber("limit", query.Limit);
            w.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    private static void Condition(Utf8JsonWriter w, QueryCondition condition)
    {
        w.WriteStartObject();
        switch (condition)
        {
            case QueryAll all:
                List(w, "all", all.Items);
                break;
            case QueryAny any:
                List(w, "any", any.Items);
                break;
            case QueryNot not:
                w.WritePropertyName("not");
                Condition(w, not.Inner);
                break;
            case QueryFieldPredicate f:
                w.WriteString("field", QueryNames.Of(f.Field));
                w.WriteString("op", QueryNames.Of(f.Op));
                w.WritePropertyName("value");
                Value(w, f.Value);
                break;
            case QueryRelationPredicate r:
                w.WriteStartObject("relation");
                w.WriteString("type", r.Type.WireName());
                w.WriteString("direction", QueryNames.Of(r.Direction));
                if (r.Role is not null) w.WriteString("role", r.Role);
                if (r.Timing is { } timing) w.WriteString("timing", QueryNames.Of(timing));
                w.WriteEndObject();
                w.WriteStartObject("target");
                w.WriteString("kind", QueryNames.Of(r.TargetKind));
                if (r.Where is not null)
                {
                    w.WritePropertyName("where");
                    Condition(w, r.Where);
                }

                w.WriteEndObject();
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(condition));
        }

        w.WriteEndObject();
    }

    private static void List(Utf8JsonWriter w, string name, IReadOnlyList<QueryCondition> items)
    {
        w.WriteStartArray(name);
        foreach (var item in items) Condition(w, item);
        w.WriteEndArray();
    }

    private static void Value(Utf8JsonWriter w, QueryValue value)
    {
        switch (value)
        {
            case QueryText t:
                w.WriteStringValue(t.Value);
                break;
            case QueryYear y:
                w.WriteNumberValue(y.Value);
                break;
            case QueryYearRange r:
                w.WriteStartArray();
                w.WriteNumberValue(r.From);
                w.WriteNumberValue(r.To);
                w.WriteEndArray();
                break;
            case QueryTexts ts:
                w.WriteStartArray();
                foreach (var v in ts.Values) w.WriteStringValue(v);
                w.WriteEndArray();
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(value));
        }
    }
}
