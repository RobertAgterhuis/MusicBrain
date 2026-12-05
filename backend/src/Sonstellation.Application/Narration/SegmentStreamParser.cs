using System.Text;
using System.Text.Json;
using Sonstellation.Domain.Catalog;
using Sonstellation.Domain.Narration;

namespace Sonstellation.Application.Narration;

/// <summary>
/// AI-07 / ADR 0007 §5: cuts the model's streamed JSON (<c>{"schemaVersion":"1.0","segments":[{…},{…}]}</c>) into complete segment objects
/// as soon as each one closes, so a segment can be validated and sent while the model is still writing the next. A small state machine over
/// characters: it tracks strings and escapes, so braces inside text never count. Each closed object is parsed on its own; anything that is
/// not a well-formed segment comes back as a rejected item (counted as dropped, never shown).
/// </summary>
public sealed class SegmentStreamParser
{
    /// <summary>A segment of at most 600 characters of text and 8 ids fits easily; anything larger is not a segment.</summary>
    public const int MaxSegmentChars = 8_000;

    private readonly StringBuilder current = new();
    private readonly StringBuilder topLevelString = new();
    private string? lastTopLevelString;
    private int depth;
    private bool inString;
    private bool escaped;
    private bool inSegmentsArray;
    private bool capturing;
    private bool oversized;

    /// <summary>Feeds the next piece of model text; returns the segments that closed in it, in order (null = a rejected object).</summary>
    public IReadOnlyList<NarrationSegment?> Feed(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var closed = new List<NarrationSegment?>();
        foreach (var c in text)
        {
            if (capturing)
            {
                if (current.Length < MaxSegmentChars) current.Append(c);
                else oversized = true;
            }

            if (inString)
            {
                if (escaped) escaped = false;
                else if (c == '\\') escaped = true;
                else if (c == '"')
                {
                    inString = false;
                    if (depth == 1) lastTopLevelString = topLevelString.ToString();
                }
                else if (depth == 1 && topLevelString.Length < 64)
                {
                    topLevelString.Append(c);
                }

                continue;
            }

            switch (c)
            {
                case '"':
                    inString = true;
                    topLevelString.Clear();
                    break;
                case '[':
                    depth++;
                    // Only the array under the top-level key "segments" holds segments (the last top-level string before it is its key).
                    if (depth == 2) inSegmentsArray = lastTopLevelString == "segments";
                    break;
                case ']':
                    if (depth == 2) inSegmentsArray = false;
                    depth--;
                    break;
                case '{':
                    depth++;
                    if (depth == 3 && inSegmentsArray && !capturing)
                    {
                        capturing = true;
                        oversized = false;
                        current.Clear().Append(c);
                    }

                    break;
                case '}':
                    depth--;
                    if (depth == 2 && capturing)
                    {
                        capturing = false;
                        closed.Add(oversized ? null : Parse(current.ToString()));
                    }

                    break;
            }
        }

        return closed;
    }

    /// <summary>One closed object as a segment, or null when a field is missing, of the wrong type, or an id is not a UUID.</summary>
    public static NarrationSegment? Parse(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            if (!root.TryGetProperty("text", out var text) || text.ValueKind != JsonValueKind.String) return null;
            if (!root.TryGetProperty("hopIndex", out var hop)) return null;
            int? hopIndex = hop.ValueKind switch
            {
                JsonValueKind.Null => null,
                JsonValueKind.Number when hop.TryGetInt32(out var i) => i,
                _ => -1,
            };
            if (hopIndex == -1) return null;
            if (!root.TryGetProperty("evidenceRelationIds", out var ids) || ids.ValueKind != JsonValueKind.Array) return null;
            var relationIds = new List<RelationId>();
            foreach (var id in ids.EnumerateArray())
            {
                if (id.ValueKind != JsonValueKind.String || !Guid.TryParseExact(id.GetString(), "D", out var guid)) return null;
                relationIds.Add(new RelationId(guid));
            }

            List<string>? snippetIds = null;
            if (root.TryGetProperty("evidenceSnippetIds", out var snippets))
            {
                if (snippets.ValueKind != JsonValueKind.Array) return null;
                snippetIds = [];
                foreach (var s in snippets.EnumerateArray())
                {
                    if (s.ValueKind != JsonValueKind.String) return null;
                    snippetIds.Add(s.GetString()!);
                }
            }

            return new NarrationSegment(hopIndex, text.GetString()!.Trim(), relationIds, snippetIds);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
