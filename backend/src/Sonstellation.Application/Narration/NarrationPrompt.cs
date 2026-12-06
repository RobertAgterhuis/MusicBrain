using System.Reflection;

namespace Sonstellation.Application.Narration;

/// <summary>
/// ADR 0007 §3: versioned prompt templates live in the repository (Prompts/*.md, embedded) and are selected by version. Changing a prompt means
/// a new file and a new version: stored narrations keep the version they were made with, and the cache key changes with it (AI-05).
/// </summary>
public static class NarrationPrompt
{
    public const string PathVersion = "narration-v2";

    /// <summary>FR-111: the prompt for a narration that includes the listener's consented notes or link labels (stored owner-scoped only).</summary>
    public const string PersonalPathVersion = "narration-personal-v1";

    /// <summary>D-06: narration is English only for now; the language is part of the cache key so Dutch can be added without a collision.</summary>
    public const string Language = "en";

    /// <summary>Upper bound on output tokens of one path narration; also the basis of the cost reservation (NFR-08).</summary>
    public const int MaxOutputTokens = 4096;

    public static string PathSystemPrompt { get; } = Load("narration-v2.md");

    public static string PersonalPathSystemPrompt { get; } = Load("narration-personal-v1.md");

    /// <summary>
    /// The JSON schema the model must answer with: contracts/narration-schema.json without the constraints structured outputs do not accept
    /// (lengths, counts, ranges). Those are checked afterwards by <see cref="Domain.Narration.EvidenceCheck"/>.
    /// </summary>
    public const string OutputSchema = """
        {
          "type": "object",
          "additionalProperties": false,
          "required": ["schemaVersion", "segments"],
          "properties": {
            "schemaVersion": { "type": "string", "enum": ["1.0"] },
            "segments": {
              "type": "array",
              "items": {
                "type": "object",
                "additionalProperties": false,
                "required": ["hopIndex", "text", "evidenceRelationIds"],
                "properties": {
                  "hopIndex": { "type": ["integer", "null"] },
                  "text": { "type": "string" },
                  "evidenceRelationIds": { "type": "array", "items": { "type": "string", "format": "uuid" } }
                }
              }
            }
          }
        }
        """;

    public static string PathUserPrompt(string bundleJson) =>
        "Narrate this route. Answer with JSON that follows the schema.\n\n<route>\n" + bundleJson + "\n</route>";

    private static string Load(string name)
    {
        var assembly = typeof(NarrationPrompt).Assembly;
        var resource = assembly.GetManifestResourceNames().Single(n => n.EndsWith("Prompts." + name, StringComparison.Ordinal));
        using var stream = assembly.GetManifestResourceStream(resource)!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd().Replace("\r\n", "\n", StringComparison.Ordinal);
    }
}
