using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Admin;
using Sonstellation.Domain.Common;
using Sonstellation.Infrastructure.Narration;

namespace Sonstellation.Evals;

/// <summary>
/// D-57 / D-28: the live eval commands (<c>record</c>, <c>query-record</c>) run on the developer's own key. The installation has no AI key
/// to borrow, and the tool never reads a user's stored key: it has no database connection at all for these commands. The key is read from
/// the environment at run time and is never a command-line argument, never written to a file, a recording or the console.
/// </summary>
internal sealed class EvalModel : IDisposable
{
    /// <summary>The developer's own provider key for a live recording.</summary>
    public const string KeyVariable = "SONSTELLATION_EVAL_AI_KEY";

    /// <summary>For <c>--provider openai-compatible</c>: the API root, e.g. <c>http://localhost:11434/v1</c> (not a secret).</summary>
    public const string BaseUrlVariable = "SONSTELLATION_EVAL_AI_BASE_URL";

    private readonly IHost host;
    private readonly AsyncServiceScope scope;

    private EvalModel(IHost host, AiProvider provider, Secret key, string? baseUrl)
    {
        this.host = host;
        scope = host.Services.CreateAsyncScope();
        Model = scope.ServiceProvider.GetRequiredService<ILanguageModel>();
        Provider = provider;
        Key = key;
        BaseUrl = baseUrl;
    }

    public ILanguageModel Model { get; }

    public AiProvider Provider { get; }

    public Secret Key { get; }

    public string? BaseUrl { get; }

    /// <summary>Null (after saying why on stderr) when the provider is unknown, or the key or the base URL is missing from the environment.</summary>
    public static EvalModel? FromEnvironment(string providerName)
    {
        if (!AdminWireNames.TryParseProvider(providerName, out var provider))
        {
            Console.Error.WriteLine("provider must be anthropic or openai-compatible");
            return null;
        }

        var key = Environment.GetEnvironmentVariable(KeyVariable)?.Trim();
        if (string.IsNullOrEmpty(key) || key.Length > Secret.MaxLength)
        {
            Console.Error.WriteLine($"Set {KeyVariable} in the environment to your own provider key (never on the command line or in a file).");
            return null;
        }

        var baseUrl = provider == AiProvider.OpenAiCompatible ? Environment.GetEnvironmentVariable(BaseUrlVariable)?.Trim() : null;
        if (provider == AiProvider.OpenAiCompatible && string.IsNullOrEmpty(baseUrl))
        {
            Console.Error.WriteLine($"Set {BaseUrlVariable} to the API root of the openai-compatible endpoint (and Ai__OpenAiCompatibleAllowedHosts unless it is loopback).");
            return null;
        }

        var builder = Host.CreateApplicationBuilder();
        builder.Services.AddSingleton(_ => new AnthropicClients());
        builder.Services.AddSingleton(new OpenAiCompatibleEndpointPolicy(
            (builder.Configuration["Ai:OpenAiCompatibleAllowedHosts"] ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries)));
        builder.Services.AddHttpClient(OpenAiCompatibleLanguageModel.HttpClientName, c => c.Timeout = TimeSpan.FromSeconds(120))
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false });
        builder.Services.AddScoped<AnthropicLanguageModel>();
        builder.Services.AddScoped<OpenAiCompatibleLanguageModel>();
        builder.Services.AddScoped<ILanguageModel, ProviderRoutingLanguageModel>();
        return new EvalModel(builder.Build(), provider, Secret.Create(key), baseUrl);
    }

    public void Dispose()
    {
        scope.Dispose();
        host.Dispose();
    }
}
