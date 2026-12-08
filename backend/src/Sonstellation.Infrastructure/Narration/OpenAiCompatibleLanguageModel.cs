using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Sonstellation.Application.Ports;

namespace Sonstellation.Infrastructure.Narration;

/// <summary>
/// ADR 0007 §2 / D-09: adapter 2, any endpoint that speaks the OpenAI chat-completions protocol (Ollama, Azure OpenAI's v1 API, vLLM).
/// The base URL is the API root, e.g. <c>http://localhost:11434/v1</c>; the call is <c>POST {base}/chat/completions</c> with streaming and a
/// strict JSON schema. SSRF guard (ADR 0009 follow-up): the host must be loopback or on the configured allow-list
/// (<c>Ai__OpenAiCompatibleAllowedHosts</c>), redirects are not followed, and the key is only sent to that host. D-57: the key is the one
/// of the request — the asker's own, entered for exactly this base URL (rule own-ai-key-v1); the adapter has no credential store and keeps
/// no key. The base URL and the allow-list stay with the administrator and the operator: a user never chooses where their key is sent.
/// </summary>
public sealed class OpenAiCompatibleLanguageModel(IHttpClientFactory http, OpenAiCompatibleEndpointPolicy policy)
    : ILanguageModel
{
    public const string HttpClientName = "openai-compatible";

    public async IAsyncEnumerable<ModelChunk> StreamAsync(LanguageModelRequest request, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.BaseUrl is null || !policy.IsAllowed(request.BaseUrl, out var baseUri))
        {
            throw new LanguageModelException(LanguageModelFailure.NotConfigured, "The openai-compatible base URL is missing or not on the allow-list.");
        }

        using var message = new HttpRequestMessage(HttpMethod.Post, new Uri(baseUri, "chat/completions"))
        {
            Content = new StringContent(Body(request), Encoding.UTF8, "application/json"),
        };
        message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", request.Key.Reveal());
        message.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));

        HttpResponseMessage response;
        try
        {
            response = await http.CreateClient(HttpClientName).SendAsync(message, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (IsTransportFailure(ex, cancellationToken))
        {
            throw new LanguageModelException(LanguageModelFailure.Unavailable, "The openai-compatible endpoint could not be reached.", ex);
        }

        using (response)
        {
            if (response.StatusCode is System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden)
            {
                // D-57: the asker's own key was refused; the endpoint's answer is not read or passed on.
                throw new LanguageModelException(LanguageModelFailure.KeyRefused, "The openai-compatible endpoint refused the key.");
            }

            if (!response.IsSuccessStatusCode)
            {
                throw new LanguageModelException(LanguageModelFailure.Unavailable,
                    $"The openai-compatible endpoint answered {(int)response.StatusCode}.");
            }

            var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            ModelUsage? usage = null;
            string? finish = null;
            while (true)
            {
                string? line;
                try
                {
                    line = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (IsTransportFailure(ex, cancellationToken))
                {
                    throw new LanguageModelException(LanguageModelFailure.Unavailable, "The openai-compatible stream broke off.", ex);
                }

                if (line is null) break;
                if (!line.StartsWith("data:", StringComparison.Ordinal)) continue;
                var data = line[5..].Trim();
                if (data == "[DONE]") break;
                var chunk = ParseChunk(data);
                if (chunk is null) continue;
                if (chunk.Value.Usage is { } u) usage = new ModelUsage(u.Input, u.Output);

                finish ??= chunk.Value.Finish;
                if (!string.IsNullOrEmpty(chunk.Value.Text)) yield return new ModelText(chunk.Value.Text);
            }

            // No usage reported (some servers ignore stream_options): nothing is yielded, so the caller bills the reservation, never zero.
            if (finish != "stop")
            {
                throw new LanguageModelException(LanguageModelFailure.Incomplete, $"The model stopped early ({finish ?? "no finish reason"}).")
                {
                    // Final only when the server sent a finish reason; a stream cut off without one has no final count.
                    UsageSoFar = finish is null ? null : usage,
                };
            }

            if (usage is not null) yield return usage;
        }
    }

    internal static string Body(LanguageModelRequest request)
    {
        var body = new JsonObject
        {
            ["model"] = request.Model,
            ["stream"] = true,
            ["stream_options"] = new JsonObject { ["include_usage"] = true },
            ["max_tokens"] = request.MaxOutputTokens,
            ["messages"] = new JsonArray(
                new JsonObject { ["role"] = "system", ["content"] = request.SystemPrompt },
                new JsonObject { ["role"] = "user", ["content"] = request.UserPrompt }),
            ["response_format"] = new JsonObject
            {
                ["type"] = "json_schema",
                ["json_schema"] = new JsonObject { ["name"] = "answer", ["strict"] = true, ["schema"] = JsonNode.Parse(request.JsonSchema) },
            },
        };
        return body.ToJsonString();
    }

    internal static (string? Text, string? Finish, (long Input, long Output)? Usage)? ParseChunk(string data)
    {
        try
        {
            using var doc = JsonDocument.Parse(data);
            var root = doc.RootElement;
            string? text = null, finish = null;
            if (root.TryGetProperty("choices", out var choices) && choices.ValueKind == JsonValueKind.Array && choices.GetArrayLength() > 0)
            {
                var choice = choices[0];
                if (choice.TryGetProperty("delta", out var delta) && delta.TryGetProperty("content", out var content)
                    && content.ValueKind == JsonValueKind.String)
                {
                    text = content.GetString();
                }

                if (choice.TryGetProperty("finish_reason", out var f) && f.ValueKind == JsonValueKind.String) finish = f.GetString();
            }

            (long, long)? usage = null;
            if (root.TryGetProperty("usage", out var u) && u.ValueKind == JsonValueKind.Object)
            {
                usage = (Count(u, "prompt_tokens"), Count(u, "completion_tokens"));
            }

            return (text, finish, usage);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // A missing, null, fractional or negative count reads as 0 instead of breaking the stream (security review L1).
    private static long Count(JsonElement usage, string name) =>
        usage.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n) ? Math.Max(0, n) : 0;

    private static bool IsTransportFailure(Exception ex, CancellationToken ct) =>
        ex is HttpRequestException or IOException || (ex is OperationCanceledException && !ct.IsCancellationRequested);
}

/// <summary>
/// ADR 0009 follow-up (SSRF): which openai-compatible endpoints the API may call. Loopback always (a local Ollama); any other host only when
/// it is listed, exactly, in configuration. The admin enters the URL; the operator decides which hosts it may point at.
/// </summary>
public sealed class OpenAiCompatibleEndpointPolicy(IEnumerable<string> allowedHosts)
{
    private readonly HashSet<string> hosts = new(allowedHosts.Select(h => h.Trim()).Where(h => h.Length > 0), StringComparer.OrdinalIgnoreCase);

    public bool IsAllowed(string baseUrl, out Uri baseUri)
    {
        baseUri = null!;
        if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var url)) return false;
        var allowed = (url.Scheme == Uri.UriSchemeHttps && (url.IsLoopback || hosts.Contains(url.Host)))
            || (url.Scheme == Uri.UriSchemeHttp && url.IsLoopback);
        if (!allowed || !string.IsNullOrEmpty(url.UserInfo) || !string.IsNullOrEmpty(url.Query) || !string.IsNullOrEmpty(url.Fragment)) return false;

        // A trailing slash makes "chat/completions" resolve under the base path instead of replacing its last segment.
        baseUri = url.AbsoluteUri.EndsWith('/') ? url : new Uri(url.AbsoluteUri + "/");
        return true;
    }
}
