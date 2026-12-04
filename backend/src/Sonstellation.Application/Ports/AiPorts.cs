using Sonstellation.Domain.Catalog;
using Sonstellation.Domain.Narration;

namespace Sonstellation.Application.Ports;

/// <summary>AI-01: provider-agnostic narration. Adapters live in Infrastructure.Ai only (architecture rule 3).</summary>
public interface INarrationService
{
    /// <summary>Streams raw segments from the model; the application validates each one (EvidenceCheck) before it reaches the client.</summary>
    IAsyncEnumerable<NarrationSegment> NarrateAsync(GroundingBundle bundle, NarrationSettings settings, CancellationToken cancellationToken);
}

/// <summary>AI-04: NL question → query object (contracts/query-schema.json). The result is validated before anything runs.</summary>
public interface IQueryInterpreter
{
    Task<string> InterpretAsync(string question, NarrationSettings settings, CancellationToken cancellationToken);
}

/// <summary>Model, prompt version and language are configuration, recorded with every output (AI-01, AI-08; FR-110 admin settings).</summary>
public sealed record NarrationSettings(string Provider, string Model, string PromptVersion, string Language);

/// <summary>AI-02: the only input a model gets. Built by deterministic code with a field allow-list (ADR 0011).</summary>
public sealed record GroundingBundle(IReadOnlyList<Relation> Relations, IReadOnlyList<TextSnippet> Snippets, DataVersion DataVersion);
