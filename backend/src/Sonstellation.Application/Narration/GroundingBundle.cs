using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Sonstellation.Application.Paths;
using Sonstellation.Domain.Catalog;
using Sonstellation.Domain.Common;
using Sonstellation.Domain.Narration;

namespace Sonstellation.Application.Narration;

/// <summary>
/// AI-02 / ADR 0007 §4 / ADR 0011: the only input a model gets. Built from a found path by <see cref="GroundingBundleBuilder"/> with a field
/// allow-list: names, relation types, roles, years, sources, the derived flag and confidence. Personal content (the listener's notes and link
/// labels) only when rule personal-data-consent-v1 allowed it (FR-111); never ids, names or other data of the user (§4).
/// </summary>
public sealed record GroundingBundle(string Json, string InputHash, GroundingScope Scope);

/// <summary>One hop as the model sees it. Property order is fixed, so the same path always gives the same JSON and the same input hash.</summary>
internal sealed record BundleHop(
    [property: JsonPropertyName("hopIndex")] int HopIndex,
    [property: JsonPropertyName("relationId")] string RelationId,
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("from")] string From,
    [property: JsonPropertyName("to")] string To,
    [property: JsonPropertyName("role")] string? Role,
    [property: JsonPropertyName("period")] string Period,
    [property: JsonPropertyName("source")] string Source,
    [property: JsonPropertyName("derived")] bool Derived,
    [property: JsonPropertyName("confidence")] double Confidence);

internal sealed record BundleDocument(
    [property: JsonPropertyName("route")] IReadOnlyList<string> Route,
    [property: JsonPropertyName("hops")] IReadOnlyList<BundleHop> Hops,
    [property: JsonPropertyName("yourNotes"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<BundleNote>? YourNotes = null,
    [property: JsonPropertyName("yourLinks"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<BundleLink>? YourLinks = null);

/// <summary>FR-111: the listener's own note on an artist of the route (scope Notes), only with consent.</summary>
internal sealed record BundleNote(
    [property: JsonPropertyName("artist")] string Artist,
    [property: JsonPropertyName("note")] string Note);

/// <summary>FR-111: the listener's own label for a link between two artists of the route (scope PersonalLinks), only with consent.</summary>
internal sealed record BundleLink(
    [property: JsonPropertyName("between")] IReadOnlyList<string> Between,
    [property: JsonPropertyName("label")] string Label);

public static class GroundingBundleBuilder
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = false };

    /// <summary>ADR 0011: a note longer than this enters a prompt cut at this many characters (a route has at most seven artists).</summary>
    public const int MaxNoteCharacters = 2_000;

    /// <summary>
    /// The bundle of a found path: one entry per hop, in walking order, plus the artist names along the route. <paramref name="personal"/>
    /// (FR-111) adds the listener's consented notes and link labels; without it the JSON is exactly the public bundle (same input hash).
    /// </summary>
    public static GroundingBundle ForPath(PathResult path, PersonalPromptData? personal = null)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (path.Hops.Count == 0 || path.Nodes.Count != path.Hops.Count + 1)
        {
            throw new ArgumentException("Only a found path with its nodes can be narrated.", nameof(path));
        }

        var hops = path.Hops.Select((r, i) => new BundleHop(
            i,
            r.Id.ToString(),
            r.Type.WireName(),
            path.Nodes[i].Name,
            path.Nodes[i + 1].Name,
            string.IsNullOrWhiteSpace(r.Role) ? null : r.Role,
            PeriodText(r.Period),
            SourceText(r),
            r.IsDerived,
            Math.Round(r.Confidence.Value, 2))).ToList();
        var names = path.Nodes.GroupBy(n => n.Id.Value).ToDictionary(g => g.Key, g => g.First().Name);
        var notes = personal?.Notes.Where(n => names.ContainsKey(n.Artist)).Select(n => new BundleNote(names[n.Artist], Cut(n.Text))).ToList();
        var links = personal?.Links.Where(l => names.ContainsKey(l.ArtistLow) && names.ContainsKey(l.ArtistHigh))
            .Select(l => new BundleLink([names[l.ArtistLow], names[l.ArtistHigh]], l.Label)).ToList();
        var json = JsonSerializer.Serialize(new BundleDocument([.. path.Nodes.Select(n => n.Name)], hops,
            notes is { Count: > 0 } ? notes : null, links is { Count: > 0 } ? links : null), Options);
        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(json)));
        var scope = new GroundingScope(path.Hops.Select(r => r.Id).ToHashSet(), new HashSet<string>(StringComparer.Ordinal), path.Hops.Count);
        return new GroundingBundle(json, hash, scope);
    }

    /// <summary>
    /// AI-06: a bundle as stored in an eval scenario (the JSON the model saw). Re-serialised through the same document type, so its input hash
    /// equals the one production computes for the same path; the scope (relation ids, hop count) is read from the hops.
    /// </summary>
    public static GroundingBundle FromJson(string json)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);
        var document = JsonSerializer.Deserialize<BundleDocument>(json, Options)
            ?? throw new ArgumentException("Not a grounding bundle.", nameof(json));
        if (document.Hops is not { Count: > 0 } || document.Route is null || document.Route.Count != document.Hops.Count + 1
            || document.Hops.Select((h, i) => h.HopIndex == i && Guid.TryParseExact(h.RelationId, "D", out _)).Contains(false))
        {
            throw new ArgumentException("A bundle needs hops numbered from 0 with UUID relation ids and one more route name than hops.", nameof(json));
        }

        var canonical = JsonSerializer.Serialize(document, Options);
        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
        var scope = new GroundingScope(document.Hops.Select(h => new RelationId(Guid.ParseExact(h.RelationId, "D"))).ToHashSet(),
            new HashSet<string>(StringComparer.Ordinal), document.Hops.Count);
        return new GroundingBundle(canonical, hash, scope);
    }

    // Cut on a character boundary, never inside a surrogate pair, and say that it was cut.
    private static string Cut(string text)
    {
        if (text.Length <= MaxNoteCharacters) return text;
        var end = char.IsHighSurrogate(text[MaxNoteCharacters - 1]) ? MaxNoteCharacters - 1 : MaxNoteCharacters;
        return string.Concat(text.AsSpan(0, end), " […]");
    }

    private static string PeriodText(Period period)
    {
        var begin = period.Begin?.Year.ToString(CultureInfo.InvariantCulture);
        var end = period.End?.Year.ToString(CultureInfo.InvariantCulture);
        return (begin, end, period.Ended) switch
        {
            (null, null, _) => "unknown",
            (not null, null, false) => $"{begin}–present",
            (not null, null, true) => $"{begin}–unknown end",
            (null, not null, _) => $"until {end}",
            _ => begin == end ? begin! : $"{begin}–{end}",
        };
    }

    // The derived edges say what they rest on (shared membership), so the narration can say so instead of presenting them as fact.
    private static string SourceText(Relation r) => r.IsDerived
        ? $"derived by Sonstellation ({r.Evidence?.RuleId ?? "rule"} {r.Evidence?.RuleVersion ?? ""})".Replace(" )", ")", StringComparison.Ordinal)
        : r.Source.ToString();
}
