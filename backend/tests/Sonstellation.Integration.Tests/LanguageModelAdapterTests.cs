using System.Net;
using System.Text;
using System.Text.Json;
using Sonstellation.Application.Narration;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Admin;
using Sonstellation.Domain.Common;
using Sonstellation.Infrastructure.Narration;

namespace Sonstellation.Integration.Tests;

// ADR 0007 §2: both adapters against a stub HTTP endpoint — wire format in, text pieces and usage out, failures mapped, key only in the header.
public sealed class LanguageModelAdapterTests
{
    private const string Key = "sk-ant-api03-TESTKEY-0123456789-abcd";

    private static LanguageModelRequest Request(AiProvider provider = AiProvider.Anthropic, string? baseUrl = null) =>
        new(provider, "claude-sonnet-5-5", baseUrl, "system text", "user text", NarrationPrompt.OutputSchema, 4096);

    private static string AnthropicStream(string stopReason, params string[] texts)
    {
        var sb = new StringBuilder();
        void Event(string name, string data) => sb.Append("event: ").Append(name).Append("\ndata: ").Append(data).Append("\n\n");
        Event("message_start", """{"type":"message_start","message":{"id":"msg_1","type":"message","role":"assistant","model":"claude-sonnet-5-5","content":[],"stop_reason":null,"stop_sequence":null,"usage":{"input_tokens":1200,"output_tokens":1,"cache_creation_input_tokens":0,"cache_read_input_tokens":0}}}""");
        Event("content_block_start", """{"type":"content_block_start","index":0,"content_block":{"type":"text","text":""}}""");
        foreach (var t in texts)
        {
            Event("content_block_delta", """{"type":"content_block_delta","index":0,"delta":{"type":"text_delta","text":""" + JsonSerializer.Serialize(t) + "}}");
        }

        Event("content_block_stop", """{"type":"content_block_stop","index":0}""");
        Event("message_delta", """{"type":"message_delta","delta":{"stop_reason":""" + "\"" + stopReason + "\"" + ""","stop_sequence":null},"usage":{"output_tokens":300}}""");
        Event("message_stop", """{"type":"message_stop"}""");
        return sb.ToString();
    }

    private static async Task<List<ModelChunk>> Collect(ILanguageModel model, LanguageModelRequest request)
    {
        var chunks = new List<ModelChunk>();
        await foreach (var c in model.StreamAsync(request, CancellationToken.None)) chunks.Add(c);
        return chunks;
    }

    private static AnthropicLanguageModel Anthropic(Stub stub, string? key = Key) =>
        new(new Credentials(key), new AnthropicClientCache(new HttpClient(stub), "http://anthropic.stub"));

    [Fact]
    public async Task Anthropic_streams_text_then_usage_with_a_structured_output_request()
    {
        var stub = new Stub(_ => Sse(AnthropicStream("end_turn", "{\"schema", "Version\":\"1.0\"}")));
        var chunks = await Collect(Anthropic(stub), Request());

        Assert.Equal("{\"schemaVersion\":\"1.0\"}", string.Concat(chunks.OfType<ModelText>().Select(t => t.Text)));
        Assert.Equal(new ModelUsage(1200, 0), Assert.IsType<ModelUsage>(chunks[0]));
        Assert.Equal(new ModelUsage(1200, 300), Assert.IsType<ModelUsage>(chunks[^1]));
        var sent = Assert.Single(stub.Requests);
        Assert.Equal("/v1/messages", sent.Path);
        // SDK 13.17 sends the API key as a bearer token; only the stored key travels, nothing from the environment or a CLI profile.
        Assert.Equal("Bearer " + Key, sent.Headers["Authorization"]);
        Assert.False(sent.Headers.ContainsKey("x-api-key"));
        using var body = JsonDocument.Parse(sent.Body);
        Assert.Equal("claude-sonnet-5-5", body.RootElement.GetProperty("model").GetString());
        Assert.Equal(4096, body.RootElement.GetProperty("max_tokens").GetInt32());
        Assert.True(body.RootElement.GetProperty("stream").GetBoolean());
        Assert.Equal("system text", body.RootElement.GetProperty("system").GetString());
        var output = body.RootElement.GetProperty("output_config");
        Assert.Equal("low", output.GetProperty("effort").GetString());
        Assert.Equal("json_schema", output.GetProperty("format").GetProperty("type").GetString());
        Assert.Equal("object", output.GetProperty("format").GetProperty("schema").GetProperty("type").GetString());
        Assert.Equal("between_tools", body.RootElement.GetProperty("thinking").GetProperty("type").GetString());
    }

    [Theory]
    [InlineData("claude-haiku-5-5")]
    [InlineData("claude-opus-5-5")]
    [InlineData("claude-sonnet-5-50")]
    public async Task Anthropic_models_other_than_sonnet_5_5_keep_the_default_thinking(string model)
    {
        var stub = new Stub(_ => Sse(AnthropicStream("end_turn", "{}")));
        await Collect(Anthropic(stub), Request() with { Model = model });
        using var body = JsonDocument.Parse(Assert.Single(stub.Requests).Body);
        Assert.False(body.RootElement.TryGetProperty("thinking", out _));
    }

    [Theory]
    [InlineData("refusal")]
    [InlineData("max_tokens")]
    public async Task Anthropic_early_stop_is_incomplete_and_reports_usage(string stopReason)
    {
        var stub = new Stub(_ => Sse(AnthropicStream(stopReason, "{\"seg")));
        var ex = await Assert.ThrowsAsync<LanguageModelException>(() => Collect(Anthropic(stub), Request()));
        Assert.Equal(LanguageModelFailure.Incomplete, ex.Failure);
        Assert.Equal(new ModelUsage(1200, 300), ex.UsageSoFar);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task Anthropic_errors_are_unavailable_and_never_carry_the_key(HttpStatusCode status)
    {
        var stub = new Stub(_ => new HttpResponseMessage(status)
        {
            Content = new StringContent("""{"type":"error","error":{"type":"api_error","message":"boom"}}""", Encoding.UTF8, "application/json"),
        });
        var ex = await Assert.ThrowsAsync<LanguageModelException>(() => Collect(Anthropic(stub), Request()));
        Assert.Equal(LanguageModelFailure.Unavailable, ex.Failure);
        Assert.DoesNotContain(Key, ex.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Anthropic_without_a_stored_key_is_not_configured_and_sends_nothing()
    {
        var stub = new Stub(_ => throw new InvalidOperationException("must not be called"));
        var ex = await Assert.ThrowsAsync<LanguageModelException>(() => Collect(Anthropic(stub, key: null), Request()));
        Assert.Equal(LanguageModelFailure.NotConfigured, ex.Failure);
        Assert.Empty(stub.Requests);
    }

    [Fact]
    public void Anthropic_clients_are_reused_per_key()
    {
        using var cache = new AnthropicClientCache();
        var first = cache.For("key-one");
        Assert.Same(first, cache.For("key-one"));
        Assert.NotSame(first, cache.For("key-two"));
    }

    private static OpenAiCompatibleLanguageModel OpenAi(Stub stub, string? key = "ollama-key", params string[] hosts) =>
        new(new Credentials(key, CredentialKind.OpenAiCompatible), new Factory(stub), new OpenAiCompatibleEndpointPolicy(hosts));

    private static string OpenAiStream(string? finish, params string[] texts) =>
        OpenAiStreamWithUsage(finish, """{"prompt_tokens":900,"completion_tokens":250}""", texts);

    private static string OpenAiStreamWithUsage(string? finish, string? usage, params string[] texts)
    {
        var sb = new StringBuilder();
        foreach (var t in texts)
        {
            sb.Append("""data: {"choices":[{"index":0,"delta":{"content":""" + JsonSerializer.Serialize(t) + """},"finish_reason":null}]}""").Append("\n\n");
        }

        if (finish is not null) sb.Append("""data: {"choices":[{"index":0,"delta":{},"finish_reason":""" + "\"" + finish + "\"}]}").Append("\n\n");
        sb.Append(""": keep-alive comment""").Append("\n\n");
        sb.Append("""data: not json""").Append("\n\n");
        if (usage is not null) sb.Append("""data: {"choices":[],"usage":""" + usage + "}").Append("\n\n");
        sb.Append("data: [DONE]\n\n");
        return sb.ToString();
    }

    [Fact]
    public async Task OpenAi_compatible_streams_text_then_usage_with_a_strict_schema()
    {
        var stub = new Stub(_ => Sse(OpenAiStream("stop", "{\"a\"", ":1}")));
        var chunks = await Collect(OpenAi(stub), Request(AiProvider.OpenAiCompatible, "http://localhost:11434/v1"));

        Assert.Equal("{\"a\":1}", string.Concat(chunks.OfType<ModelText>().Select(t => t.Text)));
        Assert.Equal(new ModelUsage(900, 250), chunks[^1]);
        var sent = Assert.Single(stub.Requests);
        Assert.Equal("http://localhost:11434/v1/chat/completions", sent.Uri);
        Assert.Equal("Bearer ollama-key", sent.Headers["Authorization"]);
        using var body = JsonDocument.Parse(sent.Body);
        Assert.True(body.RootElement.GetProperty("stream").GetBoolean());
        Assert.True(body.RootElement.GetProperty("stream_options").GetProperty("include_usage").GetBoolean());
        Assert.Equal(["system", "user"], body.RootElement.GetProperty("messages").EnumerateArray().Select(m => m.GetProperty("role").GetString()));
        var format = body.RootElement.GetProperty("response_format");
        Assert.Equal("json_schema", format.GetProperty("type").GetString());
        Assert.True(format.GetProperty("json_schema").GetProperty("strict").GetBoolean());
    }

    [Fact]
    public async Task OpenAi_compatible_without_a_key_sends_no_authorization()
    {
        var stub = new Stub(_ => Sse(OpenAiStream("stop", "{}")));
        await Collect(OpenAi(stub, key: null), Request(AiProvider.OpenAiCompatible, "http://127.0.0.1:11434/v1/"));
        Assert.False(stub.Requests[0].Headers.ContainsKey("Authorization"));
        Assert.Equal("http://127.0.0.1:11434/v1/chat/completions", stub.Requests[0].Uri);
    }

    [Fact]
    public async Task OpenAi_compatible_without_reported_usage_yields_no_usage_so_the_reservation_is_billed()
    {
        var stub = new Stub(_ => Sse(OpenAiStreamWithUsage("stop", null, "{}")));
        var chunks = await Collect(OpenAi(stub), Request(AiProvider.OpenAiCompatible, "http://localhost:11434/v1"));
        Assert.Empty(chunks.OfType<ModelUsage>());
    }

    [Theory]
    [InlineData("""{"prompt_tokens":null,"completion_tokens":-5}""", 0, 0)]
    [InlineData("""{"prompt_tokens":1.5,"completion_tokens":"7"}""", 0, 0)]
    [InlineData("""{"completion_tokens":7}""", 0, 7)]
    public async Task OpenAi_compatible_odd_usage_counts_read_as_zero(string usage, long input, long output)
    {
        var stub = new Stub(_ => Sse(OpenAiStreamWithUsage("stop", usage, "{}")));
        var chunks = await Collect(OpenAi(stub), Request(AiProvider.OpenAiCompatible, "http://localhost:11434/v1"));
        Assert.Equal(new ModelUsage(input, output), chunks.OfType<ModelUsage>().Single());
    }

    [Theory]
    [InlineData("length", true)]
    [InlineData(null, false)]
    public async Task OpenAi_compatible_early_stop_is_incomplete_and_final_only_with_a_finish_reason(string? finish, bool final)
    {
        var stub = new Stub(_ => Sse(OpenAiStream(finish, "{")));
        var ex = await Assert.ThrowsAsync<LanguageModelException>(() => Collect(OpenAi(stub), Request(AiProvider.OpenAiCompatible, "http://localhost:11434/v1")));
        Assert.Equal(LanguageModelFailure.Incomplete, ex.Failure);
        Assert.Equal(final ? new ModelUsage(900, 250) : null, ex.UsageSoFar);
    }

    [Fact]
    public async Task Anthropic_stream_cut_off_without_a_stop_reason_has_no_final_count()
    {
        var full = AnthropicStream("end_turn", "{\"seg");
        var cut = full[..full.IndexOf("event: message_delta", StringComparison.Ordinal)];
        var ex = await Assert.ThrowsAsync<LanguageModelException>(() => Collect(Anthropic(new Stub(_ => Sse(cut))), Request()));
        Assert.Equal(LanguageModelFailure.Incomplete, ex.Failure);
        Assert.Null(ex.UsageSoFar);
    }

    [Fact]
    public async Task OpenAi_compatible_http_errors_and_transport_failures_are_unavailable()
    {
        var status = new Stub(_ => new HttpResponseMessage(HttpStatusCode.BadGateway));
        Assert.Equal(LanguageModelFailure.Unavailable, (await Assert.ThrowsAsync<LanguageModelException>(() =>
            Collect(OpenAi(status), Request(AiProvider.OpenAiCompatible, "http://localhost:1/v1")))).Failure);
        var down = new Stub(_ => throw new HttpRequestException("refused"));
        Assert.Equal(LanguageModelFailure.Unavailable, (await Assert.ThrowsAsync<LanguageModelException>(() =>
            Collect(OpenAi(down), Request(AiProvider.OpenAiCompatible, "http://localhost:1/v1")))).Failure);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("http://ollama.internal/v1")]
    [InlineData("https://attacker.example/v1")]
    [InlineData("http://169.254.169.254/latest")]
    public async Task OpenAi_compatible_refuses_endpoints_off_the_allow_list_before_any_request(string? baseUrl)
    {
        var stub = new Stub(_ => throw new InvalidOperationException("must not be called"));
        var ex = await Assert.ThrowsAsync<LanguageModelException>(() =>
            Collect(OpenAi(stub, "key", "azure.example"), Request(AiProvider.OpenAiCompatible, baseUrl)));
        Assert.Equal(LanguageModelFailure.NotConfigured, ex.Failure);
        Assert.Empty(stub.Requests);
    }

    [Theory]
    [InlineData("https://azure.example/openai/v1", true)]
    [InlineData("https://AZURE.example/openai/v1", true)]
    [InlineData("http://azure.example/openai/v1", false)]
    [InlineData("https://localhost:8443/v1", true)]
    [InlineData("http://[::1]:11434/v1", true)]
    [InlineData("https://azure.example.attacker.test/v1", false)]
    [InlineData("https://user:pw@azure.example/v1", false)]
    [InlineData("https://azure.example/v1?x=1", false)]
    [InlineData("https://azure.example/v1#f", false)]
    [InlineData("not a url", false)]
    public void Endpoint_policy_allows_loopback_and_listed_https_hosts_only(string url, bool allowed) =>
        Assert.Equal(allowed, new OpenAiCompatibleEndpointPolicy([" azure.example ", ""]).IsAllowed(url, out _));

    [Fact]
    public async Task The_router_picks_the_adapter_of_the_requested_provider()
    {
        var anthropicStub = new Stub(_ => Sse(AnthropicStream("end_turn", "a")));
        var openAiStub = new Stub(_ => Sse(OpenAiStream("stop", "b")));
        var router = new ProviderRoutingLanguageModel(Anthropic(anthropicStub), OpenAi(openAiStub));
        Assert.Equal("a", (await Collect(router, Request())).OfType<ModelText>().Single().Text);
        Assert.Equal("b", ((ModelText)(await Collect(router, Request(AiProvider.OpenAiCompatible, "http://localhost:1/v1")))[0]).Text);
        Assert.Throws<LanguageModelException>(() => router.StreamAsync(Request((AiProvider)99), CancellationToken.None));
    }

    private static HttpResponseMessage Sse(string body) =>
        new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "text/event-stream") };

    internal sealed record SentRequest(string Uri, string Path, Dictionary<string, string> Headers, string Body);

    internal sealed class Stub(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<SentRequest> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var headers = request.Headers.ToDictionary(h => h.Key, h => string.Join(",", h.Value), StringComparer.OrdinalIgnoreCase);
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
            Requests.Add(new SentRequest(request.RequestUri!.AbsoluteUri, request.RequestUri.AbsolutePath, headers, body));
            return respond(request);
        }
    }

    private sealed class Factory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private sealed class Credentials(string? value, CredentialKind kind = CredentialKind.Anthropic) : ICredentialStore
    {
        public Task<Secret?> GetAsync(CredentialKind k, CancellationToken cancellationToken) =>
            Task.FromResult(k == kind && value is not null ? Secret.Create(value) : null);

        public Task<IReadOnlyList<CredentialStatus>> GetStatusAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task SetAsync(CredentialKind k, Secret secret, AuditEntry audit, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task ClearAsync(CredentialKind k, AuditEntry audit, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
