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
/// allow-list: names, relation types, roles, years, sources, the derived flag and confidence. No personal data, no free text from users.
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
    [property: JsonPropertyName("hops")] IReadOnlyList<BundleHop> Hops);

public static class GroundingBundleBuilder
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = false };

    /// <summary>The bundle of a found path: one entry per hop, in walking order, plus the artist names along the route.</summary>
    public static GroundingBundle ForPath(PathResult path)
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
        var json = JsonSerializer.Serialize(new BundleDocument([.. path.Nodes.Select(n => n.Name)], hops), Options);
        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(json)));
        var scope = new GroundingScope(path.Hops.Select(r => r.Id).ToHashSet(), new HashSet<string>(StringComparer.Ordinal), path.Hops.Count);
        return new GroundingBundle(json, hash, scope);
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
