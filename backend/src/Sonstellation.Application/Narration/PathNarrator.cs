using System.Runtime.CompilerServices;
using System.Text;
using Sonstellation.Application.Paths;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Admin;
using Sonstellation.Domain.Narration;
using Sonstellation.Domain.Paths;

namespace Sonstellation.Application.Narration;

/// <summary>One event of the narration stream (contracts/narration-schema.json, streamEvent): start, segment, end or error.</summary>
public abstract record NarrationEvent;

public sealed record NarrationStarted(
    Guid NarrationId, string Model, string PromptVersion, string DataVersion, bool Cached, bool PersonalDataIncluded = false) : NarrationEvent;

public sealed record NarrationSegmentEmitted(int Index, NarrationSegment Segment) : NarrationEvent;

public sealed record NarrationEnded(int SegmentsEmitted, int SegmentsDropped, double EvidenceCoverage) : NarrationEvent;

public sealed record NarrationFailed(string Code, string? Detail) : NarrationEvent;

/// <summary>Error codes of the stream (narration-schema.json, streamEvent error).</summary>
public static class NarrationErrorCodes
{
    public const string QuotaExceeded = "quota_exceeded";
    public const string GlobalCapReached = "global_cap_reached";
    public const string ProviderUnavailable = "provider_unavailable";
    public const string ValidationFailed = "validation_failed";
}

/// <summary>Who pays for a model call: a signed-in subject, or an anonymous bucket (a keyed hash of the client address, never the address).</summary>
public sealed record NarrationCaller(string Bucket);

/// <summary>
/// FR-052 / ADR 0007: narrates a found path. Deterministic shell around one model call:
/// 1. cache (AI-05): the same key replays the stored segments as the same events, without a model call and without using quota;
/// 2. limits (NFR-08): <see cref="ModelCallPolicy.MayCallModel"/> under the ledger's lock, reservation at the maximum cost;
/// 3. the model's JSON is cut into segments as they close; each is checked by <see cref="EvidenceCheck.IsGrounded"/> before it is emitted;
/// 4. a narration with at least one grounded segment is stored; the reservation is settled with the actual tokens (AI-08).
/// </summary>
public sealed partial class PathNarrator(
    ILanguageModel model,
    INarrationStore store,
    IAiUsageLedger ledger,
    IAdminStore settings,
    IIdGenerator ids,
    TimeProvider time,
    Microsoft.Extensions.Logging.ILogger<PathNarrator> logger,
    IPersonalNarrationSource? personal = null)
{
    public const string Kind = "path";

    /// <summary>FR-111: the cache kind of a narration that includes personal data; such narrations live only in the owner's store.</summary>
    public const string PersonalKind = "path-personal";

    /// <summary>Upper bound on one model call, headers to last token: a stalled stream must not hold the connection and the reservation.</summary>
    public static readonly TimeSpan CallDeadline = TimeSpan.FromSeconds(90);

    public async IAsyncEnumerable<NarrationEvent> NarrateAsync(PathResult path, NarrationCaller caller,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(caller);
        if (path.Outcome != PathOutcome.Found) throw new ArgumentException("Only a found path can be narrated.", nameof(path));

        var current = (await settings.GetSettingsAsync(cancellationToken).ConfigureAwait(false))?.Settings ?? AdminSettings.Defaults;
        var provider = current.Provider.WireName();
        var modelId = current.NarrationModel;
        // FR-111 / ADR 0011: personal content only through rule personal-data-consent-v1. A narration with it has its own prompt, its own key
        // (the input hash is part of it, so an edited note gives a new narration) and lives only in the owner's store, never the shared cache.
        var mine = personal is null ? null : await personal.ForPathAsync(path, current, cancellationToken).ConfigureAwait(false);
        var bundle = GroundingBundleBuilder.ForPath(path, mine);
        var promptVersion = mine is null ? NarrationPrompt.PathVersion : NarrationPrompt.PersonalPathVersion;
        var key = mine is null
            ? NarrationCacheKey.For(Kind, path.Id.Value, path.DataVersion.Value, provider, modelId, promptVersion, NarrationPrompt.Language)
            : NarrationCacheKey.For(PersonalKind, path.Id.Value + " " + bundle.InputHash, path.DataVersion.Value, provider, modelId, promptVersion,
                NarrationPrompt.Language);

        var cached = mine is null
            ? await store.FindAsync(key, cancellationToken).ConfigureAwait(false)
            : await personal!.FindAsync(mine.Owner, key, cancellationToken).ConfigureAwait(false);
        if (cached is not null)
        {
            Log.CacheHit(logger, cached.Id, key.Value);
            yield return new NarrationStarted(cached.Id, cached.Model, cached.PromptVersion, cached.DataVersion, Cached: true, mine is not null);
            for (var i = 0; i < cached.Segments.Count; i++) yield return new NarrationSegmentEmitted(i, cached.Segments[i]);
            yield return new NarrationEnded(cached.Segments.Count, cached.SegmentsDropped, cached.EvidenceCoverage);
            yield break;
        }

        var systemPrompt = mine is null ? NarrationPrompt.PathSystemPrompt : NarrationPrompt.PersonalPathSystemPrompt;
        var userPrompt = NarrationPrompt.PathUserPrompt(bundle.Json);
        var price = current.PriceFor(modelId);
        var estimatedInput = EstimateInputTokens(systemPrompt, userPrompt);
        var reservation = price?.Cost(estimatedInput, NarrationPrompt.MaxOutputTokens);
        var now = time.GetUtcNow();
        var requestId = ids.NewId();
        var decision = await ledger.TryReserveAsync(
            new UsageReservation(requestId, caller.Bucket, DateOnly.FromDateTime(now.UtcDateTime), Kind, modelId, reservation ?? 0m, now),
            usage => ModelCallPolicy.MayCallModel(usage, current.NarrationsPerUserPerDay, current.MonthlyCapEur, reservation),
            cancellationToken).ConfigureAwait(false);
        if (decision != CallDecision.Allowed)
        {
            Log.Refused(logger, decision, modelId);
            yield return new NarrationFailed(
                decision == CallDecision.QuotaReached ? NarrationErrorCodes.QuotaExceeded : NarrationErrorCodes.GlobalCapReached,
                decision switch
                {
                    CallDecision.QuotaReached => "The daily number of narrations is used up. Stored narrations stay available.",
                    CallDecision.PriceUnknown => "No price is set for the narration model, so it is not called.",
                    _ => "This month's AI budget is used up. Stored narrations stay available.",
                });
            yield break;
        }

        var narrationId = ids.NewId();

        var request = new LanguageModelRequest(current.Provider, modelId, current.OpenAiCompatibleBaseUrl, systemPrompt, userPrompt,
            NarrationPrompt.OutputSchema, NarrationPrompt.MaxOutputTokens);
        var parser = new SegmentStreamParser();
        var kept = new List<NarrationSegment>();
        var dropped = 0;
        ModelUsage? usage = null;
        string? failure = null;
        var receivedText = false;
        var nothingSent = false;
        var usageIsFinal = false;
        using var deadline = new CancellationTokenSource(CallDeadline, time);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, deadline.Token);
        var started = time.GetTimestamp();

        try
        {
            yield return new NarrationStarted(narrationId, modelId, promptVersion, path.DataVersion.Value, Cached: false, mine is not null);
            await using var chunks = model.StreamAsync(request, linked.Token).GetAsyncEnumerator(linked.Token);
            while (true)
            {
                ModelChunk chunk;
                try
                {
                    if (!await chunks.MoveNextAsync().ConfigureAwait(false))
                    {
                        usageIsFinal = usage is not null;
                        break;
                    }

                    chunk = chunks.Current;
                }
                catch (OperationCanceledException) when (deadline.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
                {
                    failure = NarrationErrorCodes.ProviderUnavailable;
                    Log.ModelFailed(logger, LanguageModelFailure.Unavailable, modelId);
                    break;
                }
                catch (LanguageModelException ex)
                {
                    // UsageSoFar comes from the provider's own stop report (max_tokens, refusal): final. Otherwise only an earlier partial count.
                    usageIsFinal = ex.UsageSoFar is not null;
                    usage = ex.UsageSoFar ?? usage;
                    nothingSent = ex.Failure == LanguageModelFailure.NotConfigured;
                    failure = ex.Failure == LanguageModelFailure.Incomplete ? NarrationErrorCodes.ValidationFailed : NarrationErrorCodes.ProviderUnavailable;
                    Log.ModelFailed(logger, ex.Failure, modelId);
                    break;
                }

                if (chunk is ModelUsage u)
                {
                    usage = u;
                    continue;
                }

                if (chunk is not ModelText text) continue;
                receivedText = true;
                foreach (var segment in parser.Feed(text.Text))
                {
                    if (segment is not null && EvidenceCheck.IsGrounded(segment, bundle.Scope))
                    {
                        kept.Add(segment);
                        yield return new NarrationSegmentEmitted(kept.Count - 1, segment);
                    }
                    else
                    {
                        dropped++;
                    }
                }
            }
        }
        finally
        {
            // Also when the client goes away mid-stream (the enumerator is disposed): the provider bills the call either way.
            await SettleAsync(requestId, price, usage, usageIsFinal, reservation, receivedText, nothingSent, estimatedInput).ConfigureAwait(false);
        }

        var latencyMs = (long)time.GetElapsedTime(started).TotalMilliseconds;
        var coverage = Coverage(kept, path.Hops.Count);
        // A personal bundle's hash is not logged: a short note could be confirmed by hashing guesses (security review 3.8, L5).
        Log.Narrated(logger, narrationId, modelId, promptVersion, mine is null ? bundle.InputHash : "personal", kept.Count, dropped, usage?.InputTokens ?? 0,
            usage?.OutputTokens ?? 0, latencyMs, mine is not null);
        if (mine is not null) Log.PersonalData(logger, narrationId, mine.ConsentIds);

        if (failure is null && kept.Count > 0)
        {
            var stored = new StoredNarration(narrationId, key, mine is null ? Kind : PersonalKind, path.Id.Value, provider, modelId, promptVersion,
                path.DataVersion.Value, NarrationPrompt.Language, bundle.InputHash, kept, dropped, coverage, usage?.InputTokens ?? 0,
                usage?.OutputTokens ?? 0, latencyMs, time.GetUtcNow());
            if (mine is null) await store.SaveAsync(stored, CancellationToken.None).ConfigureAwait(false);
            else await personal!.SaveAsync(mine, stored, CancellationToken.None).ConfigureAwait(false);
        }

        if (failure is not null)
        {
            yield return new NarrationFailed(failure, failure == NarrationErrorCodes.ProviderUnavailable
                ? "The AI provider could not be reached. Try again later."
                : "The AI answer was incomplete.");
            yield break;
        }

        if (kept.Count == 0)
        {
            yield return new NarrationFailed(NarrationErrorCodes.ValidationFailed, "No part of the AI answer could be tied to the route's sources.");
            yield break;
        }

        yield return new NarrationEnded(kept.Count, dropped, coverage);
    }

    /// <summary>AI-06 metric: share of hops covered by at least one emitted segment.</summary>
    public static double Coverage(IReadOnlyList<NarrationSegment> segments, int hopCount)
    {
        ArgumentNullException.ThrowIfNull(segments);
        if (hopCount <= 0) return 0;
        var covered = segments.Where(s => s.HopIndex is not null).Select(s => s.HopIndex!.Value).Distinct().Count();
        return Math.Round((double)covered / hopCount, 4);
    }

    /// <summary>
    /// A conservative token estimate for the reservation: one token per two UTF-8 bytes (non-Latin names take several bytes per character and
    /// more tokens), plus a margin. Real counts settle it afterwards.
    /// </summary>
    public static long EstimateInputTokens(string systemPrompt, string userPrompt)
    {
        ArgumentNullException.ThrowIfNull(systemPrompt);
        ArgumentNullException.ThrowIfNull(userPrompt);
        return ((Encoding.UTF8.GetByteCount(systemPrompt) + Encoding.UTF8.GetByteCount(userPrompt)) / 2) + 64;
    }

    private Task SettleAsync(Guid requestId, ModelPrice? price, ModelUsage? usage, bool usageIsFinal, decimal? reservation, bool receivedText,
        bool nothingSent, long estimatedInput) =>
        ModelCallSettlement.SettleAsync(ledger, requestId, price, usage, usageIsFinal, reservation, receivedText, nothingSent, estimatedInput);

    private static partial class Log
    {
        [Microsoft.Extensions.Logging.LoggerMessage(Level = Microsoft.Extensions.Logging.LogLevel.Information,
            Message = "Narration {NarrationId} replayed from cache {CacheKey}")]
        public static partial void CacheHit(Microsoft.Extensions.Logging.ILogger logger, Guid narrationId, string cacheKey);

        [Microsoft.Extensions.Logging.LoggerMessage(Level = Microsoft.Extensions.Logging.LogLevel.Warning,
            Message = "Narration refused before the model call: {Decision} (model {Model})")]
        public static partial void Refused(Microsoft.Extensions.Logging.ILogger logger, CallDecision decision, string model);

        [Microsoft.Extensions.Logging.LoggerMessage(Level = Microsoft.Extensions.Logging.LogLevel.Warning,
            Message = "Narration model call failed: {Failure} (model {Model})")]
        public static partial void ModelFailed(Microsoft.Extensions.Logging.ILogger logger, LanguageModelFailure failure, string model);

        [Microsoft.Extensions.Logging.LoggerMessage(Level = Microsoft.Extensions.Logging.LogLevel.Information,
            Message = "Narration {NarrationId}: model {Model}, prompt {PromptVersion}, input {InputHash}, kept {Kept}, dropped {Dropped}, tokens {InputTokens}/{OutputTokens}, {LatencyMs} ms, personal data {PersonalDataIncluded}")]
        public static partial void Narrated(Microsoft.Extensions.Logging.ILogger logger, Guid narrationId, string model, string promptVersion,
            string inputHash, int kept, int dropped, long inputTokens, long outputTokens, long latencyMs, bool personalDataIncluded);

        // AI-08 / ADR 0011 §8: which consents a narration rests on — ids only, never the notes or labels.
        [Microsoft.Extensions.Logging.LoggerMessage(Level = Microsoft.Extensions.Logging.LogLevel.Information,
            Message = "Narration {NarrationId} included personal data under consents {ConsentIds}")]
        public static partial void PersonalData(Microsoft.Extensions.Logging.ILogger logger, Guid narrationId, IReadOnlyList<Guid> consentIds);
    }
}
