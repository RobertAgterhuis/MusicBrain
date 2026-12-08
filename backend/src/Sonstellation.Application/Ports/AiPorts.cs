using Sonstellation.Domain.Admin;
using Sonstellation.Domain.Common;
using Sonstellation.Domain.Narration;

namespace Sonstellation.Application.Ports;

/// <summary>
/// AI-01 / ADR 0007 §1: one structured-output call to a language model, streamed. The adapters (Anthropic, OpenAI-compatible) live in
/// Infrastructure and hold no credential of their own (D-57): the key travels in the request, put there by the use case from the asker's
/// own key (<see cref="ICallerAiKey"/>). This port carries no SDK type.
/// </summary>
public interface ILanguageModel
{
    /// <summary>
    /// Streams the model's JSON text in pieces and <see cref="ModelUsage"/> as the provider reports it (the last one counts; input tokens may come
    /// first). No usage chunk when the provider reported none. Throws <see cref="LanguageModelException"/>.
    /// </summary>
    IAsyncEnumerable<ModelChunk> StreamAsync(LanguageModelRequest request, CancellationToken cancellationToken);
}

/// <summary>
/// A structured-output request: the JSON schema the answer must follow and an upper bound on output tokens (cost reservation).
/// <see cref="Key"/> is the asker's own key (D-57); a <see cref="Secret"/> never renders, so printing a request shows <c>***</c>.
/// </summary>
public sealed record LanguageModelRequest(
    AiProvider Provider,
    string Model,
    string? BaseUrl,
    string SystemPrompt,
    string UserPrompt,
    string JsonSchema,
    int MaxOutputTokens,
    Secret Key);

public abstract record ModelChunk;

public sealed record ModelText(string Text) : ModelChunk;

/// <summary>Tokens the provider reported for the call (AI-08, NFR-08 ledger).</summary>
public sealed record ModelUsage(long InputTokens, long OutputTokens) : ModelChunk;

public enum LanguageModelFailure
{
    /// <summary>The endpoint is missing or not allowed: nothing was sent.</summary>
    NotConfigured,

    /// <summary>The provider refused the asker's key (HTTP 401 or 403): nothing was generated or billed, and the key is theirs to fix.</summary>
    KeyRefused,

    /// <summary>The provider could not be reached or answered with an error (after the SDK's own retries).</summary>
    Unavailable,

    /// <summary>The provider declined the request (stop reason "refusal") or stopped before the answer was complete.</summary>
    Incomplete,
}

public sealed class LanguageModelException : Exception
{
    public LanguageModelException(LanguageModelFailure failure, string message, Exception? inner = null)
        : base(message, inner) => Failure = failure;

    public LanguageModelException()
    {
    }

    public LanguageModelException(string message)
        : base(message)
    {
    }

    public LanguageModelException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public LanguageModelFailure Failure { get; }

    /// <summary>Tokens the provider had already billed when the failure happened, when known.</summary>
    public ModelUsage? UsageSoFar { get; init; }
}

/// <summary>AI-05: stored narrations, shared across users (NFR-08). Replayed for the same cache key without calling a model.</summary>
public interface INarrationStore
{
    Task<StoredNarration?> FindAsync(NarrationCacheKey key, CancellationToken cancellationToken);

    /// <summary>Stores a completed narration; a record with the same key already stored wins (two concurrent misses, first one kept).</summary>
    Task SaveAsync(StoredNarration narration, CancellationToken cancellationToken);
}

/// <summary>AI-05 / AI-08: a completed narration with everything needed to trace it (no prompt text: the input hash identifies the bundle).</summary>
public sealed record StoredNarration(
    Guid Id,
    NarrationCacheKey Key,
    string Kind,
    string Subject,
    string Provider,
    string Model,
    string PromptVersion,
    string DataVersion,
    string Language,
    string InputHash,
    IReadOnlyList<NarrationSegment> Segments,
    int SegmentsDropped,
    double EvidenceCoverage,
    long InputTokens,
    long OutputTokens,
    long LatencyMs,
    DateTimeOffset CreatedAt);

/// <summary>
/// NFR-08 / ADR 0007 §7 / D-57: the AI usage ledger, per caller. A reservation is written before a model call, under a lock per caller so two
/// concurrent requests of one user cannot both take their last euro, and keyed by request id so a retried request does not reserve twice.
/// </summary>
public interface IAiUsageLedger
{
    /// <summary>
    /// Reads the usage of the reservation's own bucket that counts against the limits (nobody else's), asks <paramref name="decide"/>, and
    /// writes the reservation only when allowed.
    /// </summary>
    Task<CallDecision> TryReserveAsync(UsageReservation reservation, Func<UsageSnapshot, CallDecision> decide, CancellationToken cancellationToken);

    /// <summary>
    /// D-57: one caller's usage in the month of <paramref name="day"/> (UTC) — what counts against their cap and, per kind, their calls
    /// today and this month, tokens and cost. Only rows of <paramref name="bucket"/> are read.
    /// </summary>
    Task<UsageSummary> GetUsageAsync(string bucket, DateOnly day, CancellationToken cancellationToken);

    /// <summary>Replaces the reservation by the actual cost.</summary>
    Task SettleAsync(Guid requestId, ModelUsage usage, decimal costEur, CancellationToken cancellationToken);

    /// <summary>Gives a reservation back when the call never reached the provider.</summary>
    Task ReleaseAsync(Guid requestId, CancellationToken cancellationToken);
}

/// <summary>
/// One caller's month: <see cref="SpentEur"/> is exactly what a reservation counts against the cap (settled cost plus open reservations).
/// </summary>
public sealed record UsageSummary(string Month, decimal SpentEur, IReadOnlyList<UsageLine> Lines);

/// <summary>One kind of model call (<c>path</c> narrations, <c>query</c> questions) of one caller.</summary>
public sealed record UsageLine(string Kind, int CallsToday, int CallsThisMonth, long InputTokens, long OutputTokens, decimal CostEur);

/// <summary>One reservation: who (the signed-in caller's bucket), which day and month (UTC), what kind and model, how much at most.</summary>
public sealed record UsageReservation(Guid RequestId, string Bucket, DateOnly Day, string Kind, string Model, decimal ReservedEur, DateTimeOffset At);
