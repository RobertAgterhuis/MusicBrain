using System.Runtime.CompilerServices;
using System.Text.Json;
using Anthropic;
using Anthropic.Exceptions;
using Anthropic.Models.Messages;
using Sonstellation.Application.Ports;

namespace Sonstellation.Infrastructure.Narration;

/// <summary>
/// ADR 0007 §2 / D-09 / D-57: adapter 1, the official Anthropic SDK. Streams a structured-output Messages call with the key of the request
/// — the asker's own. The adapter has no credential store, reads no key from configuration or the environment, and keeps none between
/// calls. Low effort: narration restates given facts, it needs no deep reasoning.
/// </summary>
public sealed class AnthropicLanguageModel(AnthropicClients clients) : ILanguageModel
{
    public async IAsyncEnumerable<ModelChunk> StreamAsync(LanguageModelRequest request, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var client = clients.For(request.Key.Reveal());
        var parameters = new MessageCreateParams
        {
            Model = request.Model,
            MaxTokens = request.MaxOutputTokens,
            System = request.SystemPrompt,
            Messages = [new UserMessageParam { Content = request.UserPrompt }],
            OutputConfig = new OutputConfig { Effort = Effort.Low, Format = new JsonOutputFormat { Schema = SchemaOf(request.JsonSchema) } },
            Thinking = ThinkingFor(request.Model),
        };

        long inputTokens = 0, outputTokens = 0;
        string? stopReason = null;
        await using var events = client.Messages.CreateStreaming(parameters, cancellationToken).GetAsyncEnumerator(cancellationToken);
        while (true)
        {
            RawMessageStreamEvent e;
            try
            {
                if (!await events.MoveNextAsync().ConfigureAwait(false)) break;
                e = events.Current;
            }
            catch (Exception ex) when (ex is AnthropicUnauthorizedException or AnthropicForbiddenException)
            {
                // D-57: the asker's own key was refused. The inner exception is not kept: nothing of the provider's answer about a key
                // travels further than this line.
                throw new LanguageModelException(LanguageModelFailure.KeyRefused, "The Anthropic API refused the key.");
            }
            catch (Exception ex) when (IsProviderFailure(ex, cancellationToken))
            {
                // No UsageSoFar: a broken stream has no final count (the input count was already reported as a chunk).
                throw new LanguageModelException(LanguageModelFailure.Unavailable, "The Anthropic API call failed.", ex);
            }

            if (e.TryPickStart(out var start))
            {
                // Billed from here on: report it at once, so a client that leaves before the first text still pays for the input.
                inputTokens = start.Message.Usage.InputTokens;
                yield return new ModelUsage(inputTokens, 0);
            }
            else if (e.TryPickContentBlockDelta(out var delta) && delta.Delta.TryPickText(out var text))
            {
                yield return new ModelText(text.Text);
            }
            else if (e.TryPickDelta(out var messageDelta))
            {
                outputTokens = messageDelta.Usage.OutputTokens;
                stopReason = messageDelta.Delta.StopReason?.Raw();
            }
        }

        var usage = new ModelUsage(inputTokens, outputTokens);
        if (stopReason is not ("end_turn" or "stop_sequence"))
        {
            // "refusal", "max_tokens" or a stream that ended without a stop reason: the JSON is not complete.
            // Only the provider's own stop report carries a final count; a stream cut off without one has none.
            throw new LanguageModelException(LanguageModelFailure.Incomplete, $"The model stopped early ({stopReason ?? "no stop reason"}).")
            {
                UsageSoFar = stopReason is null ? null : usage,
            };
        }

        yield return usage;
    }

    internal static Dictionary<string, JsonElement> SchemaOf(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.Clone(), StringComparer.Ordinal);
    }

    // A cancelled client request is not a provider failure: it ends the stream as cancelled.
    /// <summary>
    /// D-21 (first segment &lt; 3 s): narration retells a given bundle and needs no thinking before its first word. Claude Sonnet 5.5 turns
    /// thinking off only with <c>between_tools</c>, which every other model rejects with a 400; those keep the default (adaptive at effort
    /// low, where simple requests mostly skip thinking). Measured on the full dump, 2026-12-05: see ADR 0007 amendment 2.3b.
    /// </summary>
    internal static ThinkingConfigParam? ThinkingFor(string model) =>
        model is "claude-sonnet-5-5" || model.StartsWith("claude-sonnet-5-5-", StringComparison.Ordinal)
            ? (ThinkingConfigParam)new ThinkingConfigBetweenTools()
            : null;

    private static bool IsProviderFailure(Exception ex, CancellationToken ct) =>
        ex is AnthropicApiException or HttpRequestException or IOException or JsonException
        || (ex is OperationCanceledException && !ct.IsCancellationRequested);
}

/// <summary>
/// D-57: one SDK client per call, made for the key of that call and forgotten with it — no client, key or fingerprint of a key is kept
/// between calls, so one user's key can never be the one another user's call goes out with. (Before D-57 one client was cached for the
/// installation key.) Only the HTTP connections are shared: the SDK puts the key on each request, not on the shared
/// <see cref="HttpClient"/> (LanguageModelAdapterTests proves both). Tests pass their own HTTP client and base URL (a stub server).
/// </summary>
public sealed class AnthropicClients(HttpClient? httpClient = null, string? baseUrl = null) : IDisposable
{
    private readonly bool ownsHttp = httpClient is null;
    private readonly HttpClient http = httpClient ?? new HttpClient(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) });

    public AnthropicClient For(string apiKey) => baseUrl is null
        ? new AnthropicClient { ApiKey = apiKey, MaxRetries = 2, Timeout = TimeSpan.FromSeconds(60), HttpClient = http }
        : new AnthropicClient { ApiKey = apiKey, MaxRetries = 0, Timeout = TimeSpan.FromSeconds(10), HttpClient = http, BaseUrl = baseUrl };

    public void Dispose()
    {
        if (ownsHttp) http.Dispose();
    }
}
