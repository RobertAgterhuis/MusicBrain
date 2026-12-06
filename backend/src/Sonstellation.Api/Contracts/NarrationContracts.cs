using System.Text.Json.Serialization;

namespace Sonstellation.Api.Contracts;

// FR-052 / AI-07: the SSE events of GET /api/v1/narration/path, one JSON object per event (contracts/narration-schema.json, streamEvent).
// "type" comes first and doubles as the SSE event name.

public sealed record NarrationStartEvent(string NarrationId, string Model, string PromptVersion, string DataVersion, bool Cached, bool PersonalDataIncluded)
{
    [JsonPropertyOrder(-1)]
    public string Type => "start";
}

public sealed record NarrationSegmentDto(
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] int? HopIndex,
    string Text,
    IReadOnlyList<Guid> EvidenceRelationIds,
    IReadOnlyList<string>? EvidenceSnippetIds);

public sealed record NarrationSegmentEvent(int Index, NarrationSegmentDto Segment)
{
    [JsonPropertyOrder(-1)]
    public string Type => "segment";
}

public sealed record NarrationEndEvent(int SegmentsEmitted, int SegmentsDropped, double EvidenceCoverage)
{
    [JsonPropertyOrder(-1)]
    public string Type => "end";
}

public sealed record NarrationErrorEvent(string Code, string? Detail)
{
    [JsonPropertyOrder(-1)]
    public string Type => "error";
}
