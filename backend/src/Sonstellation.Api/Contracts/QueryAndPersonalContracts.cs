using System.ComponentModel;
using System.Text.Json;

namespace Sonstellation.Api.Contracts;

/// <summary>FR-080: an NL question (at most 300 characters), or an edited interpreted query to run again — exactly one of the two.</summary>
public sealed record QueryRequest(string? Question, JsonElement? InterpretedQuery);

/// <summary>FR-080: outcome found, cannot_express, invalid (errors say why; nothing ran) or timed_out. The interpreted query (contracts/query-schema.json, canonical form) is shown to the visitor and can be edited; null when none was read. Of the model's answer only the validated query (its values included) is returned, never its reason.</summary>
public sealed record QueryResponse(
    string Outcome,
    JsonElement? InterpretedQuery,
    IReadOnlyList<ArtistSummaryDto> Results,
    bool Truncated,
    IReadOnlyList<string> Errors,
    string? Model,
    string? PromptVersion,
    string? DataVersion,
    IReadOnlyList<string> Rules);

/// <summary>FR-090: the signed-in account. No name or e-mail: the personal layer stores neither (NFR-06).</summary>
public sealed record MeResponse(
    Guid Id,
    DateTimeOffset CreatedAt,
    [property: System.ComponentModel.Description("True when the caller's role is administrator (D-60: from the user list, or the break-glass account).")]
    bool IsAdministrator,
    [property: System.ComponentModel.Description("The caller's role on the user list: user, data-manager or administrator.")]
    string Role,
    [property: System.ComponentModel.Description("What the role allows (rule rights-matrix-v1), e.g. use-app, manage-users.")]
    IReadOnlyList<string> Rights);

/// <summary>FR-091: a map in the owner's list. Visibility: private or shared_link (D-41).</summary>
public sealed record MapSummaryDto(Guid Id, string Name, int NodeCount, string Visibility, DateTimeOffset UpdatedAt);

/// <summary>FR-091: a signed-in visit to an artist page, recorded as a trail step (rule trail-session-v1).</summary>
public sealed record TrailStepRequest(Guid Artist, string Lens, int? Year);

public sealed record TrailStepResponse(Guid TrailId, int StepCount);

/// <summary>FR-091: a trail with its distinct artists in first-visit order; keptMapId when it was kept as a map.</summary>
public sealed record TrailDto(Guid Id, DateTimeOffset StartedAt, DateTimeOffset LastStepAt, int StepCount, Guid? KeptMapId, IReadOnlyList<ArtistSummaryDto> Artists);

public sealed record KeepTrailRequest(string? Name, string? Description);

/// <summary>FR-091: create a map (no version) or change one (the version you loaded; a stale one answers 409).</summary>
public sealed record MapRequest(string? Name, string? Description, IReadOnlyList<Guid>? Artists, int? Version);

public sealed record MapCreatedResponse(Guid Id);

/// <summary>FR-091 / FR-100: a map with its artists and the catalog relations among them; shareToken only for the owner (D-41).</summary>
public sealed record MapResponse(
    Guid Id, string Name, string? Description, int Version, string Visibility, string? ShareToken, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt,
    IReadOnlyList<ArtistSummaryDto> Artists, IReadOnlyList<RelationDto> Relations, bool RelationsComplete, string DataVersion,
    IReadOnlyList<MapNoteDto> Notes, IReadOnlyList<PersonalLinkDto> PersonalLinks, IReadOnlyList<Guid> Favourites, IReadOnlyList<ArtistTagsDto> Tags);

/// <summary>D-41: a shared map as anyone with the link sees it: read-only, nothing about the owner.</summary>
public sealed record SharedMapResponse(
    string Name, string? Description, DateTimeOffset UpdatedAt, IReadOnlyList<ArtistSummaryDto> Artists, IReadOnlyList<RelationDto> Relations,
    bool RelationsComplete, string DataVersion, IReadOnlyList<MapNoteDto> Notes, IReadOnlyList<SharedPersonalLinkDto> PersonalLinks);

/// <summary>FR-092: the map owner's note on one of the map's artists (Markdown as written; render it sanitised).</summary>
public sealed record MapNoteDto(Guid Artist, string Body);

/// <summary>FR-093: the owner's own link between two artists (undirected, personal-link-v1) — never a catalogue relation.</summary>
public sealed record PersonalLinkDto(Guid Id, Guid From, Guid To, string Label);

/// <summary>FR-093 / D-41: a personal link on a shared map, as anyone with the link sees it.</summary>
public sealed record SharedPersonalLinkDto(Guid From, Guid To, string Label);

/// <summary>FR-094: the owner's tags on one artist of the map.</summary>
public sealed record ArtistTagsDto(Guid Artist, IReadOnlyList<string> Names);

/// <summary>FR-093: a personal link as the artist page lists it, with the other artist.</summary>
public sealed record ArtistPersonalLinkDto(Guid Id, ArtistSummaryDto Other, string Label);

/// <summary>FR-093: create a link between two artists with your own label (1–60 characters).</summary>
public sealed record PersonalLinkRequest(Guid From, Guid To, string? Label);

/// <summary>FR-093: the id of a new personal link.</summary>
public sealed record PersonalLinkCreatedResponse(Guid Id);

/// <summary>FR-093: change a link's label.</summary>
public sealed record PersonalLinkLabelRequest(string? Label);

/// <summary>FR-094: your favourite flag and tags on an artist (the request replaces both; tags without artists are removed).</summary>
public sealed record ArtistMarksDto(bool Favourite, IReadOnlyList<string?>? Tags);

/// <summary>FR-094: one of your tags and how many artists carry it.</summary>
public sealed record TagCountDto(string Name, int Count);

/// <summary>FR-092: a note on a catalogue target. Kind: artist, release-group or relation. Body: Markdown as written (render it sanitised).</summary>
public sealed record NoteResponse(string Kind, Guid Target, string Body, int Version, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);

/// <summary>FR-092: create a note (no version) or change it (the version you loaded; a stale one answers 409).</summary>
public sealed record NoteRequest(string? Body, int? Version);

/// <summary>FR-092: one saved version of a note, newest first.</summary>
public sealed record NoteVersionDto(int Version, string Body, DateTimeOffset ChangedAt);

public sealed record ShareResponse(string Token);

public sealed record NoteDto(Guid Id, string TargetKind, Guid TargetId, string Markdown, int Version, DateTimeOffset UpdatedAt);


/// <summary>FR-111 / D-57: your AI consent per scope, the provider your content would go to, and whether you have a usable key of your own (without one nothing personal is sent).</summary>
public sealed record ConsentOverviewResponse(
    [property: Description("One entry per scope: notes, personalLinks.")] IReadOnlyList<ConsentStateDto> Scopes,
    [property: Description("The configured AI provider: anthropic or openai-compatible.")] string Provider,
    [property: Description("True when you have your own AI key for the provider and address in use; personal content only ever travels on your own key.")] bool OwnKeyUsable,
    [property: Description("The rule that decides: personal-data-consent-v2.")] string Rule);

/// <summary>D-57: your own AI use: where your key goes, its state (never the key), your cap, this month's usage, and the installation's limits and prices.</summary>
public sealed record OwnAiResponse(
    [property: Description("The AI provider this installation uses: anthropic or openai-compatible. Set by an administrator.")] string Provider,
    [property: Description("For openai-compatible: the address your key is sent to; null for anthropic.")] string? BaseUrl,
    string NarrationModel,
    string QueryModel,
    OwnAiKeyDto Key,
    [property: Description("Your own monthly cap in euro; model calls stop when this month's estimated cost would pass it.")] decimal MonthlyCapEur,
    [property: Description("True while you have not chosen a cap yourself (the default of 5 euro applies).")] bool CapIsDefault,
    [property: Description("The month the usage is for, yyyy-MM (UTC).")] string Month,
    [property: Description("This month's estimated cost in euro, from the installation's price table; your provider's invoice decides.")] decimal SpentEur,
    IReadOnlyList<OwnAiUsageDto> Usage,
    int NarrationsPerDay,
    int QueriesPerDay,
    IReadOnlyList<ModelPriceDto> Prices,
    [property: Description("The rule that binds a key to a provider and address: own-ai-key-v1.")] string Rule);

/// <summary>D-57: write-only. state = not_set, usable, or other_endpoint (entered for another provider or address than the one in use now: enter a key again). hint = the last 4 characters of a key of 20 or more.</summary>
public sealed record OwnAiKeyDto(string State, string? Hint, DateTimeOffset? SetAt);

/// <summary>D-57: your model calls of one kind (narration, query): today (UTC) against the daily limit, and this month with tokens and estimated cost.</summary>
public sealed record OwnAiUsageDto(string Kind, int CallsToday, int CallsThisMonth, long InputTokens, long OutputTokens, decimal CostEur);

/// <summary>D-57: your own AI key. It is stored encrypted for your account only and never returned.</summary>
public sealed record OwnAiKeyRequest(string? Key);

/// <summary>D-57: your own monthly cap in euro, 0 to 1000 in whole cents.</summary>
public sealed record OwnAiCapRequest(decimal MonthlyCapEur);

/// <summary>FR-111: one scope's consent: active now, when last given and when withdrawn (absent when never).</summary>
public sealed record ConsentStateDto(string Scope, bool Active, Guid? ConsentId, DateTimeOffset? GrantedAt, DateTimeOffset? RevokedAt);

/// <summary>FR-095: a map as a playlist, one list per service (rule playlist-v1); links open the service's own artist page.</summary>
public sealed record MapPlaylistResponse(Guid MapId, string MapName, string Rule, IReadOnlyList<ProviderPlaylistDto> Providers);

/// <summary>One service's list in map order; <c>missing</c> names the map's artists without a page on it.</summary>
public sealed record ProviderPlaylistDto([property: Description("youtube, spotify or deezer (D-05 order).")] string Provider, IReadOnlyList<PlaylistEntryDto> Entries, IReadOnlyList<Guid> Missing);

/// <summary>An artist's page on one service, rebuilt from the parsed id.</summary>
public sealed record PlaylistEntryDto(Guid Artist, string Name, string Url);

/// <summary>FR-097: the re-import report, one item per file of the uploaded vault (rule vault-import-v1).</summary>
public sealed record VaultImportResponse(string Rule, IReadOnlyList<VaultImportItemDto> Items);

/// <summary>One file: applied, deleted, unchanged, conflict (both texts and Sonstellation's version, for the person to choose), invalid or ignored (with a reason code).</summary>
public sealed record VaultImportItemDto(
    string Path, [property: Description("applied, deleted, unchanged, conflict, invalid or ignored.")] string Outcome, Guid? Artist, string? Reason,
    string? VaultText, string? CurrentText, int? CurrentVersion);
