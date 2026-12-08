using System.Runtime.CompilerServices;
using System.Text;
using Sonstellation.Application.Paths;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Admin;
using Sonstellation.Domain.Narration;
using Sonstellation.Domain.Paths;
using Sonstellation.Domain.Personal;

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

    /// <summary>D-57: the asker's own monthly cap is used up (there is no installation-wide cap).</summary>
    public const string CapReached = "cap_reached";

    /// <summary>The administrator set no price for the model, so it is never called (fail closed).</summary>
    public const string PriceUnknown = "price_unknown";

    /// <summary>D-57: a new narration needs a model call, and no model is ever called for an anonymous caller.</summary>
    public const string SignInRequired = "sign_in_required";

    /// <summary>D-57: the asker has stored no AI key of their own; nobody else's is ever used.</summary>
    public const string NoKey = "no_key";

    /// <summary>D-57: the asker's key was entered for another provider or base URL than the installation uses now; it is not sent.</summary>
    public const string KeyOtherEndpoint = "key_other_endpoint";

    /// <summary>D-57: the provider refused the asker's key.</summary>
    public const string KeyRefused = "key_refused";

    public const string ProviderUnavailable = "provider_unavailable";
    public const string ValidationFailed = "validation_failed";
}

/// <summary>
/// FR-052 / ADR 0007 / D-57: narrates a found path. Deterministic shell around one model call:
/// 1. cache (AI-05): the same key replays the stored segments as the same events, without a model call, without a key and without using
///    quota — for anyone, also a caller without a key of their own (the cache of narrations over public data is shared);
/// 2. the asker's own key (D-57): a new narration is made only for a signed-in caller whose own key fits the installation's provider
///    endpoint — never with anyone else's key, and there is no installation key;
/// 3. limits (NFR-08): <see cref="ModelCallPolicy.MayCallModel"/> under the ledger's lock with the asker's own usage and monthly cap,
///    reservation at the maximum cost;
/// 4. the model's JSON is cut into segments as they close; each is checked by <see cref="EvidenceCheck.IsGrounded"/> before it is emitted;
/// 5. a narration with at least one grounded segment is stored; the reservation is settled with the actual tokens (AI-08).
/// </summary>
public sealed partial class PathNarrator(
    ILanguageModel model,
    INarrationStore store,
    IAiUsageLedger ledger,
    IAdminStore settings,
    ICallerAiKey keys,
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

    /// <param name="path">A found path.</param>
    /// <param name="caller">The signed-in caller's ledger bucket; null for an anonymous caller, who gets stored narrations only.</param>
    /// <param name="cancellationToken">Ends the stream; a call already made is still settled.</param>
    public async IAsyncEnumerable<NarrationEvent> NarrateAsync(PathResult path, NarrationCaller? caller,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (path.Outcome != PathOutcome.Found) throw new ArgumentException("Only a found path can be narrated.", nameof(path));

        var current = (await settings.GetSettingsAsync(cancellationToken).ConfigureAwait(false))?.Settings ?? AdminSettings.Defaults;
        var provider = current.Provider.WireName();
        var modelId = current.NarrationModel;
        // D-57: the asker's own key for the endpoint in use now — its state only; the key itself is read at the moment of the call.
        var binding = current.KeyBinding;
        var own = caller is null ? null : await keys.GetAsync(binding, cancellationToken).ConfigureAwait(false);
        var ownKeyUsable = own?.KeyState == OwnAiKeyState.Usable;
        // FR-111 / ADR 0011: personal content only through rule personal-data-consent-v2, so only when the call would run on the asker's own
        // key. A narration with it has its own prompt, its own cache key (the input hash is part of it, so an edited note gives a new
        // narration) and lives only in the owner's store, never the shared cache.
        var mine = personal is null ? null : await personal.ForPathAsync(path, ownKeyUsable, cancellationToken).ConfigureAwait(false);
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

        // D-57: from here on a model would be called, and only the asker's own key may pay for it. No key, no call — never another key.
        if (caller is null || own is null)
        {
            Log.NoOwnKey(logger, NarrationErrorCodes.SignInRequired, modelId);
            yield return new NarrationFailed(NarrationErrorCodes.SignInRequired, "Sign in and add your own AI key to have a new story told.");
            yield break;
        }

        if (!ownKeyUsable)
        {
            var code = own.KeyState == OwnAiKeyState.OtherEndpoint ? NarrationErrorCodes.KeyOtherEndpoint : NarrationErrorCodes.NoKey;
            Log.NoOwnKey(logger, code, modelId);
            yield return new NarrationFailed(code, own.KeyState == OwnAiKeyState.OtherEndpoint
                ? "Your AI key was entered for another provider or address than this installation uses now. Enter a key for the current one."
                : "No story is stored for this route yet, and a new one is told only with your own AI key. Add your key first.");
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
            usage => ModelCallPolicy.MayCallModel(usage, current.NarrationsPerUserPerDay, own.MonthlyCapEur, reservation),
            cancellationToken).ConfigureAwait(false);
        if (decision != CallDecision.Allowed)
        {
            Log.Refused(logger, decision, modelId);
            yield return decision switch
            {
                CallDecision.QuotaReached => new NarrationFailed(NarrationErrorCodes.QuotaExceeded,
                    "The daily number of narrations is used up. Stored narrations stay available."),
                CallDecision.PriceUnknown => new NarrationFailed(NarrationErrorCodes.PriceUnknown,
                    "No price is set for the narration model, so it is not called."),
                _ => new NarrationFailed(NarrationErrorCodes.CapReached,
                    "Your own monthly AI cap is used up. Stored narrations stay available."),
            };
            yield break;
        }

        // The key itself, only now: after every check that could still refuse the call. Gone meanwhile (removed in another tab) = no call.
        var ownKey = await keys.RevealAsync(binding, cancellationToken).ConfigureAwait(false);
        if (ownKey is null)
        {
            await ledger.ReleaseAsync(requestId, CancellationToken.None).ConfigureAwait(false);
            Log.NoOwnKey(logger, NarrationErrorCodes.NoKey, modelId);
            yield return new NarrationFailed(NarrationErrorCodes.NoKey, "Your AI key is no longer stored. Add your key first.");
            yield break;
        }

        var narrationId = ids.NewId();

        var request = new LanguageModelRequest(current.Provider, modelId, current.OpenAiCompatibleBaseUrl, systemPrompt, userPrompt,
            NarrationPrompt.OutputSchema, NarrationPrompt.MaxOutputTokens, ownKey);
        var parser = new SegmentStreamParser();
        var kept = new List<NarrationSegment>();
        var dropped = 0;
        ModelUsage? usage = null;
        string? failure = null;
        var receivedText = false;
        var nothingSent = false;
        var keyRefused = false;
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
                    keyRefused = ex.Failure == LanguageModelFailure.KeyRefused;
                    failure = ex.Failure switch
                    {
                        LanguageModelFailure.Incomplete => NarrationErrorCodes.ValidationFailed,
                        LanguageModelFailure.KeyRefused => NarrationErrorCodes.KeyRefused,
                        _ => NarrationErrorCodes.ProviderUnavailable,
                    };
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
            await ModelCallSettlement.SettleAsync(ledger, requestId, price, usage, usageIsFinal, reservation, receivedText, nothingSent, estimatedInput,
                keyRefused).ConfigureAwait(false);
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
            yield return new NarrationFailed(failure, failure switch
            {
                NarrationErrorCodes.ProviderUnavailable => "The AI provider could not be reached. Try again later.",
                NarrationErrorCodes.KeyRefused => "The AI provider refused your key. Check it and enter it again.",
                _ => "The AI answer was incomplete.",
            });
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

    private static partial class Log
    {
        [Microsoft.Extensions.Logging.LoggerMessage(Level = Microsoft.Extensions.Logging.LogLevel.Information,
            Message = "Narration not made, no model called: {Code} (model {Model})")]
        public static partial void NoOwnKey(Microsoft.Extensions.Logging.ILogger logger, string code, string model);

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
