using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Sonstellation.Application.Access;
using Sonstellation.Application.Ports;
using Sonstellation.Infrastructure.Ops;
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
        // Slice 4.9: every graph of the host reaches the user list (the list-user command, setup's first administrator) …
        Assert.NotNull(provider.GetService<IAccessStore>());
        // … and the worker runs invitations, also where no Keycloak is configured: the job then fails with a reason instead of the host.
        Assert.NotNull(provider.GetService<IInvitationAccounts>());
        Assert.Contains(provider.GetServices<IJobRunner>(), r => r is InviteAccountJobRunner);
    }

    /// <summary>The worker with both Keycloak clients configured: the setup client and the lasting invitations client are separate credentials.</summary>
    [Fact]
    public void The_worker_graph_builds_with_the_invitations_client()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Worker:DataRoot"] = Path.GetTempPath(),
            ["Keycloak:AdminUrl"] = "http://keycloak.example.invalid:8080",
            ["Keycloak:SetupClientSecret"] = "setup-secret-for-this-test",
            ["Keycloak:InvitationsClientSecret"] = "invitations-secret-for-this-test",
        }).Build();
        var setup = KeycloakAdminOptions.FromConfiguration(configuration);
        var invitations = KeycloakAdminOptions.InvitationsFromConfiguration(configuration);
        Assert.Equal(("sonstellation-setup", "sonstellation-invitations"), (setup!.ClientId, invitations!.ClientId));
        Assert.NotEqual(setup.ClientSecret, invitations.ClientSecret);

        var services = Base();
        services.AddSonstellationDataProtection(configuration, requireProtectedKeyRing: false, persistKeyRing: false);
        services.AddSonstellationWorker(WorkerOptions.FromConfiguration(configuration), setup, invitations: invitations);

        using var provider = services.BuildServiceProvider(Validate);
        Assert.NotNull(provider.GetService<IInvitationAccounts>());
    }
}
