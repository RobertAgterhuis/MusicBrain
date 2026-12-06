using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Sonstellation.Domain.Catalog;
using Sonstellation.Domain.Query;

namespace Sonstellation.Application.Query;

/// <summary>
/// FR-080 / AI-04: prompt <c>nl-query-v1</c> and the JSON schema the model answers with. Structured outputs accept no recursive schema, so the
/// query shape of contracts/query-schema.json is unrolled: conditions nest <see cref="RelationLevels"/> relation and
/// <see cref="BooleanLevels"/> all/any/not level per relation. That is the most the provider's grammar compiler accepts (measured
/// 2026-12-06: two relation levels, or one with two boolean levels, are refused as "compiled grammar is too large"); an edited query may
/// nest deeper, up to <see cref="QueryRules"/>' limits. Sizes and ranges are left out (structured outputs refuse them) and checked
/// afterwards by <see cref="QueryReader"/> and <see cref="QueryRules"/>.
/// </summary>
public static class QueryPrompt
{
    public const string Version = "nl-query-v1";

    public const int MaxOutputTokens = 2048;

    public const int MaxQuestionLength = 300;

    public const int RelationLevels = 1;

    public const int BooleanLevels = 1;

    public const string OutcomeQuery = "query";

    public const string OutcomeCannotExpress = "cannot_express";

    public static string SystemPrompt { get; } = Load("nl-query-v1.md");

    public static string OutputSchema { get; } = BuildSchema();

    public static string UserPrompt(string question)
    {
        ArgumentNullException.ThrowIfNull(question);
        return "Translate this question into a query. Answer with JSON that follows the schema.\n\n<question>\n" + question + "\n</question>";
    }

    private static string BuildSchema()
    {
        var defs = new JsonObject
        {
            ["field"] = Obj(new JsonObject
            {
                ["field"] = Enum(QueryNames.Fields.Where(f => f != QueryField.Label).Select(QueryNames.Of)),
                ["op"] = Enum(QueryNames.Ops.Select(QueryNames.Of)),
                ["value"] = new JsonObject
                {
                    ["anyOf"] = new JsonArray(
                        new JsonObject { ["type"] = "string" },
                        new JsonObject { ["type"] = "integer" },
                        new JsonObject { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "string" } },
                        new JsonObject { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "integer" } }),
                },
            }, "field", "op", "value"),
        };

        for (var r = 0; r <= RelationLevels; r++)
        {
            for (var b = 0; b <= BooleanLevels; b++)
            {
                var options = new JsonArray(Ref("field"));
                if (b > 0)
                {
                    var inner = Name(r, b - 1);
                    options.Add(Obj(new JsonObject { ["all"] = new JsonObject { ["type"] = "array", ["items"] = Ref(inner) } }, "all"));
                    options.Add(Obj(new JsonObject { ["any"] = new JsonObject { ["type"] = "array", ["items"] = Ref(inner) } }, "any"));
                    options.Add(Obj(new JsonObject { ["not"] = Ref(inner) }, "not"));
                }

                if (r > 0)
                {
                    options.Add(Obj(new JsonObject
                    {
                        ["relation"] = Obj(new JsonObject
                        {
                            ["type"] = Enum(Enum<RelationType>().Select(t => t.WireName())),
                            ["direction"] = Enum(QueryNames.Directions.Select(QueryNames.Of)),
                            ["role"] = new JsonObject { ["type"] = "string" },
                        }, "type", "direction"),
                        ["target"] = Obj(new JsonObject
                        {
                            ["kind"] = Enum(QueryNames.TargetKinds.Select(QueryNames.Of)),
                            ["where"] = Ref(Name(r - 1, BooleanLevels)),
                        }, "kind"),
                    }, "relation", "target"));
                }

                defs[Name(r, b)] = new JsonObject { ["anyOf"] = options };
            }
        }

        var query = Obj(new JsonObject
        {
            ["schemaVersion"] = Enum([InterpretedQuery.SchemaVersion]),
            ["find"] = Enum(["artist"]),
            ["where"] = Ref(Name(RelationLevels, BooleanLevels)),
            ["orderBy"] = new JsonObject
            {
                ["type"] = "array",
                ["items"] = Obj(new JsonObject
                {
                    ["field"] = Enum(QueryNames.OrderFields.Select(QueryNames.Of)),
                    ["direction"] = Enum(["asc", "desc"]),
                }, "field", "direction"),
            },
            ["limit"] = new JsonObject { ["type"] = "integer" },
        }, "schemaVersion", "find", "where");

        var root = Obj(new JsonObject
        {
            ["outcome"] = Enum([OutcomeQuery, OutcomeCannotExpress]),
            ["query"] = new JsonObject { ["anyOf"] = new JsonArray(query, new JsonObject { ["type"] = "null" }) },
            ["reason"] = new JsonObject { ["anyOf"] = new JsonArray(new JsonObject { ["type"] = "string" }, new JsonObject { ["type"] = "null" }) },
        }, "outcome", "query", "reason");
        root["$defs"] = defs;
        return root.ToJsonString(new JsonSerializerOptions { WriteIndented = false });
    }

    private static string Name(int relations, int booleans) =>
        string.Create(CultureInfo.InvariantCulture, $"condition_r{relations}_b{booleans}");

    private static JsonObject Ref(string name) => new() { ["$ref"] = "#/$defs/" + name };

    private static JsonObject Enum(IEnumerable<string> values) => new()
    {
        ["type"] = "string",
        ["enum"] = new JsonArray([.. values.Select(v => (JsonNode)JsonValue.Create(v)!)]),
    };

    private static JsonObject Obj(JsonObject properties, params string[] required) => new()
    {
        ["type"] = "object",
        ["additionalProperties"] = false,
        ["required"] = new JsonArray([.. required.Select(r => (JsonNode)JsonValue.Create(r)!)]),
        ["properties"] = properties,
    };

    private static T[] Enum<T>() where T : struct, System.Enum => System.Enum.GetValues<T>();

    private static string Load(string name)
    {
        var assembly = typeof(QueryPrompt).Assembly;
        var resource = assembly.GetManifestResourceNames().Single(n => n.EndsWith("Prompts." + name, StringComparison.Ordinal));
        using var stream = assembly.GetManifestResourceStream(resource)!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd().Replace("\r\n", "\n", StringComparison.Ordinal);
    }
}
