using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Sonstellation.Application.Ports;
using Sonstellation.Infrastructure.Admin;
using Sonstellation.Infrastructure.Ingest;
using Sonstellation.Infrastructure.Ingest.Jobs;
using Sonstellation.Infrastructure.Platform;

namespace Sonstellation.Integration.Tests;

/// <summary>
/// The ingest host's service graphs build with the validation a Development host applies (found at the 4.1 merge: every command but
/// <c>worker</c> failed at start because the job payload protector was registered without the key ring it needs).
/// </summary>
public sealed class IngestCompositionTests
{
    private const string ConnectionString = "Host=localhost;Database=unused;Username=unused";

    private static ServiceCollection Base()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<IIdGenerator, GuidV7IdGenerator>();
        services.AddSonstellationIngest(ConnectionString);
        return services;
    }

    private static readonly ServiceProviderOptions Validate = new() { ValidateOnBuild = true, ValidateScopes = true };

    [Fact]
    public void The_command_line_graph_builds_without_a_key_ring()
    {
        using var provider = Base().BuildServiceProvider(Validate);
        Assert.Null(provider.GetService<IJobPayloadProtector>());
    }

    [Fact]
    public void The_worker_graph_builds_with_the_shared_key_ring()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Worker:DataRoot"] = Path.GetTempPath(),
        }).Build();
        var services = Base();
        services.AddSonstellationDataProtection(configuration, requireProtectedKeyRing: false, persistKeyRing: false);
        services.AddSonstellationWorker(WorkerOptions.FromConfiguration(configuration));

        using var provider = services.BuildServiceProvider(Validate);
        Assert.NotNull(provider.GetService<IJobPayloadProtector>());
    }
}
