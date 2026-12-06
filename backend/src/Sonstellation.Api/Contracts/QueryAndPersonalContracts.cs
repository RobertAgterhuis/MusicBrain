using System.Text.Json;

namespace Sonstellation.Api.Contracts;

/// <summary>FR-080: an NL question, or an edited interpreted query to run again.</summary>
public sealed record QueryRequest(string? Question, JsonElement? InterpretedQuery);

/// <summary>The interpreted query is always shown to the user (FR-080); it conforms to contracts/query-schema.json.</summary>
public sealed record QueryResponse(JsonElement InterpretedQuery, IReadOnlyList<ArtistSummaryDto> Results, bool Truncated, string Model, string PromptVersion, string DataVersion);

/// <summary>FR-090: the signed-in account. No name or e-mail: the personal layer stores neither (NFR-06).</summary>
public sealed record MeResponse(Guid Id, DateTimeOffset CreatedAt, bool IsAdministrator);

public sealed record MapSummaryDto(Guid Id, string Name, int NodeCount, string Visibility, DateTimeOffset UpdatedAt);

public sealed record NoteDto(Guid Id, string TargetKind, Guid TargetId, string Markdown, int Version, DateTimeOffset UpdatedAt);

public sealed record PersonalLinkDto(Guid Id, Guid From, Guid To, string Label, Guid? MapId);
