using Sonstellation.Application.Ports;
using Sonstellation.Domain.Admin;

namespace Sonstellation.Infrastructure.Narration;

/// <summary>ADR 0007 §2: the provider is an admin setting (FR-110), so the adapter is chosen per request, not at start-up.</summary>
public sealed class ProviderRoutingLanguageModel(AnthropicLanguageModel anthropic, OpenAiCompatibleLanguageModel openAiCompatible) : ILanguageModel
{
    public IAsyncEnumerable<ModelChunk> StreamAsync(LanguageModelRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return request.Provider switch
        {
            AiProvider.Anthropic => anthropic.StreamAsync(request, cancellationToken),
            AiProvider.OpenAiCompatible => openAiCompatible.StreamAsync(request, cancellationToken),
            _ => throw new LanguageModelException(LanguageModelFailure.NotConfigured, $"Unknown provider {request.Provider}."),
        };
    }
}
