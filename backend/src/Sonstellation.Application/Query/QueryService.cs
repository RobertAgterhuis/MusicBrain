using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Sonstellation.Application.Narration;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Admin;
using Sonstellation.Domain.Catalog;
using Sonstellation.Domain.Narration;
using Sonstellation.Domain.Personal;
using Sonstellation.Domain.Query;

namespace Sonstellation.Application.Query;

public enum QueryAnswerOutcome
{
    /// <summary>The query ran; the results may be empty.</summary>
    Found,

    /// <summary>The question asks for something the query language cannot say (the model said so).</summary>
    CannotExpress,

    /// <summary>The query (the model's or the visitor's edit) failed the schema or the semantic checks; nothing ran.</summary>
    Invalid,

    TimedOut,

    /// <summary>Too many queries run at once; nothing ran.</summary>
    Busy,

    QuotaReached,

    /// <summary>D-57: the asker's own monthly cap is used up.</summary>
    CapReached,
    PriceUnknown,
    ProviderUnavailable,

    /// <summary>D-57: a question needs a model call, and no model is ever called for an anonymous caller.</summary>
    SignInRequired,

    /// <summary>D-57: the asker has stored no AI key of their own; nobody else's is ever used.</summary>
    NoKey,

    /// <summary>D-57: the asker's key was entered for another provider or base URL than the installation uses now; it is not sent.</summary>
    KeyOtherEndpoint,

    /// <summary>D-57: the provider refused the asker's key.</summary>
    KeyRefused,
}

/// <summary>
/// The answer to a question or an edited query. <see cref="QueryJson"/> is the canonical query (shown as chips, editable) when one was read;
/// <see cref="Errors"/> lists why a query was refused. <see cref="Model"/> and <see cref="PromptVersion"/> are null when no model was asked.
/// </summary>
public sealed record QueryAnswer(
    QueryAnswerOutcome Outcome,
    string? QueryJson,
    IReadOnlyList<Artist> Results,
    bool Truncated,
    IReadOnlyList<string> Errors,
    string? Model,
    string? PromptVersion,
    string? DataVersion);

/// <summary>
/// FR-080 / AI-04 / NFR-08 / D-57: "ask a question". A question goes to the configured query model (quota kind <c>query</c>, D-07) with
/// prompt <c>nl-query-v1</c>, on the asker's own key only — no key of their own, no model call, never anyone else's key; whatever comes
/// back passes <see cref="QueryReader"/> and <see cref="QueryRules"/> before the deterministic executor runs it with the server's cap. An
/// edited query skips the model, needs no key and costs nothing. The model never sees the catalogue and its text never reaches the
/// visitor: only the validated query and the artists the executor found.
/// </summary>
public sealed partial class QueryService(
    ILanguageModel model,
    IQueryExecutor executor,
    IAiUsageLedger ledger,
    IAdminStore settings,
    ICallerAiKey keys,
    IIdGenerator ids,
    TimeProvider time,
    ILogger<QueryService> logger)
{
    public const string Kind = "query";

    public const int ResultCap = 50;

    public static readonly TimeSpan CallDeadline = TimeSpan.FromSeconds(30);

    /// <summary>Runs a query the visitor edited (canonical JSON from an earlier answer, possibly changed): no model call.</summary>
    public async Task<QueryAnswer> RunAsync(string queryJson, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(queryJson);
        return await ExecuteAsync(QueryReader.Read(queryJson), null, null, cancellationToken).ConfigureAwait(false);
    }

    /// <param name="question">The visitor's question.</param>
    /// <param name="caller">The signed-in caller's ledger bucket; null for an anonymous caller, for whom no model is called.</param>
    /// <param name="cancellationToken">Ends the request; a call already made is still settled.</param>
    public async Task<QueryAnswer> AskAsync(string question, NarrationCaller? caller, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(question);
        if (question.Length > QueryPrompt.MaxQuestionLength) throw new ArgumentException("The question is too long.", nameof(question));

        var current = (await settings.GetSettingsAsync(cancellationToken).ConfigureAwait(false))?.Settings ?? AdminSettings.Defaults;
        var modelId = current.QueryModel;

        // D-57: only the asker's own key may pay for the call. No key, no call — never another key, and there is no installation key.
        var binding = current.KeyBinding;
        var own = caller is null ? null : await keys.GetAsync(binding, cancellationToken).ConfigureAwait(false);
        if (caller is null || own is null) return NoOwnKey(QueryAnswerOutcome.SignInRequired, modelId);
        if (own.KeyState != OwnAiKeyState.Usable)
        {
            return NoOwnKey(own.KeyState == OwnAiKeyState.OtherEndpoint ? QueryAnswerOutcome.KeyOtherEndpoint : QueryAnswerOutcome.NoKey, modelId);
        }

        var userPrompt = QueryPrompt.UserPrompt(question.Trim());
        var price = current.PriceFor(modelId);
        var estimatedInput = PathNarrator.EstimateInputTokens(QueryPrompt.SystemPrompt + QueryPrompt.OutputSchema, userPrompt);
        var reservation = price?.Cost(estimatedInput, QueryPrompt.MaxOutputTokens);
        var now = time.GetUtcNow();
        var requestId = ids.NewId();
        var decision = await ledger.TryReserveAsync(
            new UsageReservation(requestId, caller.Bucket, DateOnly.FromDateTime(now.UtcDateTime), Kind, modelId, reservation ?? 0m, now),
            usage => ModelCallPolicy.MayCallModel(usage, current.QueriesPerUserPerDay, own.MonthlyCapEur, reservation),
            cancellationToken).ConfigureAwait(false);
        if (decision != CallDecision.Allowed)
        {
            Log.Refused(logger, decision, modelId);
            var outcome = decision switch
            {
                CallDecision.QuotaReached => QueryAnswerOutcome.QuotaReached,
                CallDecision.PriceUnknown => QueryAnswerOutcome.PriceUnknown,
                _ => QueryAnswerOutcome.CapReached,
            };
            return Empty(outcome, modelId);
        }

        // The key itself, only now: after every check that could still refuse the call. Gone meanwhile (removed in another tab) = no call.
        var ownKey = await keys.RevealAsync(binding, cancellationToken).ConfigureAwait(false);
        if (ownKey is null)
        {
            await ledger.ReleaseAsync(requestId, CancellationToken.None).ConfigureAwait(false);
            return NoOwnKey(QueryAnswerOutcome.NoKey, modelId);
        }

        var text = new StringBuilder();
        ModelUsage? usage = null;
        var usageIsFinal = false;
        var nothingSent = false;
        var keyRefused = false;
        var failed = false;
        var request = new LanguageModelRequest(current.Provider, modelId, current.OpenAiCompatibleBaseUrl, QueryPrompt.SystemPrompt, userPrompt,
            QueryPrompt.OutputSchema, QueryPrompt.MaxOutputTokens, ownKey);
        using var deadline = new CancellationTokenSource(CallDeadline, time);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, deadline.Token);
        try
        {
            await foreach (var chunk in model.StreamAsync(request, linked.Token).ConfigureAwait(false))
            {
                if (chunk is ModelUsage u) usage = u;
                else if (chunk is ModelText t) text.Append(t.Text);
            }

            usageIsFinal = usage is not null;
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            failed = true;
        }
        catch (LanguageModelException ex)
        {
            usageIsFinal = ex.UsageSoFar is not null;
            usage = ex.UsageSoFar ?? usage;
            nothingSent = ex.Failure == LanguageModelFailure.NotConfigured;
            keyRefused = ex.Failure == LanguageModelFailure.KeyRefused;
            failed = true;
            Log.ModelFailed(logger, ex.Failure, modelId);
        }
        finally
        {
            await ModelCallSettlement.SettleAsync(ledger, requestId, price, usage, usageIsFinal, reservation, text.Length > 0, nothingSent,
                estimatedInput, keyRefused).ConfigureAwait(false);
        }

        if (failed) return Empty(keyRefused ? QueryAnswerOutcome.KeyRefused : QueryAnswerOutcome.ProviderUnavailable, modelId);

        var (wrapperOutcome, queryElement) = Unwrap(text.ToString());
        Log.Interpreted(logger, requestId, modelId, QueryPrompt.Version, wrapperOutcome is QueryPrompt.OutcomeQuery or QueryPrompt.OutcomeCannotExpress ? wrapperOutcome : "unreadable", usage?.InputTokens ?? 0, usage?.OutputTokens ?? 0);
        if (wrapperOutcome == QueryPrompt.OutcomeCannotExpress) return Empty(QueryAnswerOutcome.CannotExpress, modelId);
        if (wrapperOutcome != QueryPrompt.OutcomeQuery || queryElement is null)
        {
            return new QueryAnswer(QueryAnswerOutcome.Invalid, null, [], false, ["$: the model's answer was not a query"], modelId, QueryPrompt.Version, null);
        }

        return await ExecuteAsync(QueryReader.Read(queryElement), modelId, QueryPrompt.Version, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The model's wrapper: its outcome and the query as JSON text (null when absent or not an object).</summary>
    public static (string? Outcome, string? Query) Unwrap(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        try
        {
            using var doc = JsonDocument.Parse(text, new JsonDocumentOptions { MaxDepth = QueryReader.MaxJsonDepth });
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return (null, null);
            var outcome = doc.RootElement.TryGetProperty("outcome", out var o) && o.ValueKind == JsonValueKind.String ? o.GetString() : null;
            var query = doc.RootElement.TryGetProperty("query", out var q) && q.ValueKind == JsonValueKind.Object ? q.GetRawText() : null;
            return (outcome, query);
        }
        catch (JsonException)
        {
            return (null, null);
        }
    }

    private async Task<QueryAnswer> ExecuteAsync(QueryReadResult read, string? modelId, string? promptVersion, CancellationToken cancellationToken)
    {
        if (read.Query is not { } query) return new QueryAnswer(QueryAnswerOutcome.Invalid, null, [], false, read.Errors, modelId, promptVersion, null);
        var canonical = QueryWriter.Write(query);
        var errors = QueryRules.Validate(query);
        if (errors.Count > 0) return new QueryAnswer(QueryAnswerOutcome.Invalid, canonical, [], false, errors, modelId, promptVersion, null);

        var run = await executor.RunAsync(query, Math.Min(query.Limit, ResultCap), cancellationToken).ConfigureAwait(false);
        Log.Ran(logger, run.Outcome, run.Results.Count, run.Truncated);
        return run.Outcome switch
        {
            QueryRunOutcome.TimedOut => new QueryAnswer(QueryAnswerOutcome.TimedOut, canonical, [], false, [], modelId, promptVersion, run.DataVersion.Value),
            QueryRunOutcome.Busy => new QueryAnswer(QueryAnswerOutcome.Busy, canonical, [], false, [], modelId, promptVersion, run.DataVersion.Value),
            _ => new QueryAnswer(QueryAnswerOutcome.Found, canonical, run.Results, run.Truncated, [], modelId, promptVersion, run.DataVersion.Value),
        };
    }

    private static QueryAnswer Empty(QueryAnswerOutcome outcome, string modelId) =>
        new(outcome, null, [], false, [], modelId, QueryPrompt.Version, null);

    private QueryAnswer NoOwnKey(QueryAnswerOutcome outcome, string modelId)
    {
        Log.NoOwnKey(logger, outcome, modelId);
        return Empty(outcome, modelId);
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "Question not interpreted, no model called: {Outcome} (model {Model})")]
        public static partial void NoOwnKey(ILogger logger, QueryAnswerOutcome outcome, string model);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Question refused before the model call: {Decision} (model {Model})")]
        public static partial void Refused(ILogger logger, CallDecision decision, string model);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Query model call failed: {Failure} (model {Model})")]
        public static partial void ModelFailed(ILogger logger, LanguageModelFailure failure, string model);

        [LoggerMessage(Level = LogLevel.Information,
            Message = "Question {RequestId}: model {Model}, prompt {PromptVersion}, outcome {Outcome}, tokens {InputTokens}/{OutputTokens}")]
        public static partial void Interpreted(ILogger logger, Guid requestId, string model, string promptVersion, string outcome, long inputTokens, long outputTokens);

        [LoggerMessage(Level = LogLevel.Information, Message = "Query ran: {Outcome}, {Count} results, truncated {Truncated}")]
        public static partial void Ran(ILogger logger, QueryRunOutcome outcome, int count, bool truncated);
    }
}
