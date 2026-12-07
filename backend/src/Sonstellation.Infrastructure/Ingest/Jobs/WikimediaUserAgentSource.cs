using Microsoft.Extensions.DependencyInjection;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Ops;

namespace Sonstellation.Infrastructure.Ingest.Jobs;

/// <summary>
/// The User-Agent the Wikimedia download sends (Wikimedia policy: a contact). Slice 4.2: the contact entered at setup or on the admin screen
/// (audited, rule wikimedia-contact-v1) wins; <c>Wikimedia__UserAgent</c> from the environment is the fallback for installations that set it
/// before 4.2. Null when neither exists (the job then fails with configuration_missing).
/// </summary>
public sealed class WikimediaUserAgentSource(IServiceScopeFactory scopes, WorkerOptions options)
{
    public async Task<string?> GetAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var stored = await scope.ServiceProvider.GetRequiredService<IAdminStore>().GetSettingsAsync(cancellationToken).ConfigureAwait(false);
        var contact = stored?.Settings.WikimediaContact;
        return WikimediaContact.IsValid(contact) ? WikimediaContact.UserAgent(contact!) : options.WikimediaUserAgent;
    }
}
