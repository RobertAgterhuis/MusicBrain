using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Sonstellation.Application.Narration;
using Sonstellation.Application.Ports;

namespace Sonstellation.Infrastructure.Narration;

public static class NarrationServiceCollectionExtensions
{
    /// <summary>FR-052 / ADR 0007: the narration use case, its two model adapters, the narration cache and the AI usage ledger.</summary>
    public static IServiceCollection AddSonstellationNarration(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        services.AddSingleton(_ => new AnthropicClientCache());
        services.AddSingleton(new OpenAiCompatibleEndpointPolicy(
            (configuration["Ai:OpenAiCompatibleAllowedHosts"] ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries)));
        services.AddHttpClient(OpenAiCompatibleLanguageModel.HttpClientName, c => c.Timeout = TimeSpan.FromSeconds(120))
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false });
        services.AddScoped<AnthropicLanguageModel>();
        services.AddScoped<OpenAiCompatibleLanguageModel>();
        services.AddScoped<ILanguageModel, ProviderRoutingLanguageModel>();
        services.AddScoped<INarrationStore, PostgresNarrationStore>();
        services.AddScoped<IAiUsageLedger, PostgresAiUsageLedger>();
        services.AddScoped<PathNarrator>();
        return services;
    }
}
