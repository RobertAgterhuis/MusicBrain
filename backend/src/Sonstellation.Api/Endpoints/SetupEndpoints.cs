using System.Net;
using Microsoft.AspNetCore.Http.HttpResults;
using Sonstellation.Api.Contracts;
using Sonstellation.Application.Ops;
using Sonstellation.Domain.Admin;
using Sonstellation.Domain.Ops;
using Sonstellation.Infrastructure.Ops;

namespace Sonstellation.Api.Endpoints;

/// <summary>
/// D-52: who setup answers. <see cref="Local"/>: networks whose clients count as local besides loopback (<c>Setup__LocalNetworks</c>, CIDR list;
/// in Docker Compose the host gateway as the web container sees it — every client of a published port appears to come from there, so it proves
/// "this computer" only while the port is published on loopback). <see cref="Binding"/>: the address the ports are published on
/// (<c>Setup__BindAddress</c>, in Compose from <c>SONSTELLATION_BIND_ADDRESS</c>); <see cref="TrustedProxyHops"/>: proxies in front of the web tier
/// (<c>Setup__TrustedProxyHops</c>) — rule setup-access-v2 lets the gateway count only behind a loopback binding without proxies, and closes
/// setup altogether when published elsewhere. <see cref="Hosts"/>: host names accepted besides loopback names (rule setup-host-v1:
/// <c>Setup__AllowedHosts</c>, e.g. <c>api</c> for the web container's calls, plus the host of <c>Site__PublicUrl</c>).
/// <see cref="WebHosts"/>: browser origins accepted besides loopback (rule setup-origin-v1: the host of <c>Site__PublicUrl</c>).
/// </summary>
public sealed record SetupNetworks(
    IReadOnlyCollection<IPNetwork> Local, IReadOnlyCollection<string> Hosts, IReadOnlyCollection<string> WebHosts, SetupBinding Binding, int TrustedProxyHops)
{
    public static SetupNetworks FromConfiguration(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var cidrs = configuration.GetSection("Setup:LocalNetworks").Get<string[]>() ?? [];
        var networks = new List<IPNetwork>();
        foreach (var cidr in cidrs.Where(c => !string.IsNullOrWhiteSpace(c)))
        {
            if (!IPNetwork.TryParse(cidr.Trim(), out var network))
            {
                throw new InvalidOperationException($"Setup__LocalNetworks holds '{cidr}', which is not a CIDR network such as 172.31.0.1/32.");
            }

            networks.Add(network);
        }

        var hopsText = configuration["Setup:TrustedProxyHops"];
        var hops = 0;
        if (!string.IsNullOrWhiteSpace(hopsText)
            && (!int.TryParse(hopsText.Trim(), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out hops) || hops > 16))
        {
            throw new InvalidOperationException("Setup__TrustedProxyHops must be a whole number from 0 to 16 (the proxies in front of the web tier).");
        }

        var webHosts = Uri.TryCreate(configuration["Site:PublicUrl"], UriKind.Absolute, out var site) ? new[] { site.Host } : [];
        var hosts = (configuration.GetSection("Setup:AllowedHosts").Get<string[]>() ?? [])
            .Where(h => !string.IsNullOrWhiteSpace(h)).Select(h => h.Trim()).Concat(webHosts).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return new SetupNetworks(networks, hosts, webHosts, SetupAccess.BindingOf(configuration["Setup:BindAddress"]), hops);
    }
}

/// <summary>
/// D-49 / D-51 / D-52 / ADR 0018 "Slice 4.2": the first-run setup. Rule setup-access-v2 decides whether anything answers: only while setup is not
/// completed, and only to a local client (loopback or <see cref="SetupNetworks"/>, on the vouched client address after the forwarded-headers
/// middleware); the status alone is public until completion. Everything else is a 404 — there is nothing to discover. Never cached, except the
/// status for a few seconds.
/// </summary>
internal static class SetupEndpoints
{
    /// <summary>The status answers non-local clients too, and may be cached briefly (the web tier asks it on every page until setup completes).</summary>
    private sealed record PublicStatus;

    public const int StatusMaxAgeSeconds = 5;

    public static RouteGroupBuilder MapSetup(this RouteGroupBuilder api)
    {
        var setup = api.MapGroup("/setup").WithTags("Setup")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .AddEndpointFilter(async (ctx, next) =>
            {
                var http = ctx.HttpContext;
                var phase = await http.RequestServices.GetRequiredService<InstallationPhaseCache>().GetAsync(http.RequestAborted);
                var networks = http.RequestServices.GetRequiredService<SetupNetworks>();
                var local = SetupAccess.IsLocal(http.Connection.RemoteIpAddress, networks.Local, networks.Binding, networks.TrustedProxyHops);
                var isStatus = http.GetEndpoint()?.Metadata.GetMetadata<PublicStatus>() is not null;
                // Rules setup-host-v1 and setup-origin-v1: a loopback client is not enough. A page whose name was rebound to 127.0.0.1, or any
                // site the operator's browser visits, could otherwise drive setup from that browser (DNS rebinding, cross-site requests).
                var trusted = SetupAccess.IsAllowedHost(http.Request.Host.Host, networks.Hosts)
                    && (HttpMethods.IsGet(http.Request.Method) || SetupAccess.IsTrustedOrigin(
                        http.Request.Headers.Origin.Count > 0 ? http.Request.Headers.Origin.ToString() : null,
                        http.Request.Headers.TryGetValue("Sec-Fetch-Site", out var site) ? site.ToString() : null, networks.WebHosts));
                if (!trusted || !SetupAccess.Answers(phase, local, isStatus)) return TypedResults.NotFound();
                http.Response.Headers.CacheControl = isStatus ? $"private, max-age={StatusMaxAgeSeconds}" : "no-store";
                try
                {
                    return await next(ctx);
                }
                catch (SetupClosedException)
                {
                    return TypedResults.NotFound();
                }
            });
        setup.MapGet("/status", GetStatus).WithName("getSetupStatus").WithMetadata(new PublicStatus())
            .WithSummary("The installation's phase while setup is not completed; afterwards 404 (D-49, rule setup-access-v2).");
        setup.MapGet("/progress", GetProgress).WithName("getSetupProgress")
            .WithSummary("Setup progress for the local setup screen: probe, disk estimates, the data chain with its log, the first administrator (D-49).");
        setup.MapPost("/probe", Probe).WithName("probeSetupSources")
            .WithSummary("Measure the sources' sizes and the worker's free disk space (a probe job; a running or recent one is reused).");
        setup.MapPost("/start", Start).WithName("startSetupImport")
            .WithSummary("Queue the download and import of the chosen sources (MusicBrainz required). 409 while a data chain runs.");
        setup.MapPut("/wikimedia-contact", SetWikimediaContact).WithName("setSetupWikimediaContact")
            .WithSummary("The contact Wikimedia asks for in the User-Agent: an e-mail address or an https URL (audited as setup).");
        setup.MapPut("/keys/anthropic", SetAnthropicKey).WithName("setSetupAnthropicKey")
            .WithSummary("The Anthropic API key, write-only and encrypted (ADR 0009, audited as setup). An empty value skips.");
        setup.MapPost("/admin", CreateAdmin).WithName("createSetupAdmin")
            .WithSummary("Queue the first administrator's account in Keycloak (D-51); e-mail and password are encrypted until the job ends.");
        setup.MapPost("/finish", Finish).WithName("finishSetup")
            .WithSummary("Complete setup for good (rule setup-finish-v1); 409 names what is missing. Afterwards every setup endpoint answers 404.");
        return api;
    }

    private static async Task<Ok<SetupStatusDto>> GetStatus(InstallationPhaseCache phase, CancellationToken ct) =>
        TypedResults.Ok(new SetupStatusDto(PhaseName(await phase.GetAsync(ct))));

    private static async Task<Ok<SetupProgressDto>> GetProgress(SetupService setup, CancellationToken ct)
    {
        var p = await setup.GetProgressAsync(ct);
        return TypedResults.Ok(new SetupProgressDto(
            PhaseName(p.Phase),
            p.Probe is null ? null : JobEndpoints.ToDto(p.Probe),
            p.ProbeResult is not { } r ? null : new SetupProbeDto(
                [.. r.Sources.Select(s => new SetupProbeSourceDto(s.Source.Name(), s.Version, s.Bytes, s.ErrorCode))],
                r.DataFreeBytes, r.DatabaseFreeBytes, r.SharedDisk, r.CheckedAt),
            [.. p.Estimates.Select(e => new SetupEstimateDto([.. e.Sources.Select(s => s.Name())], e.Demand.Files, e.Demand.DatabaseGrowth,
                e.Decision.Allowed, e.Decision.Required, e.Decision.Free, e.Decision.Disk.ToString().ToLowerInvariant()))],
            [.. p.Chain.Select(JobEndpoints.ToDto)],
            [.. p.Log.Select(l => new JobLogLineDto(l.Sequence, l.At, l.Level.ToString().ToLowerInvariant(), l.Message))],
            p.Admin is null ? null : JobEndpoints.ToDto(p.Admin),
            p.WikimediaContactSet,
            p.AnthropicKeySet,
            p.Missing));
    }

    private static async Task<Accepted<SetupJobAcceptedDto>> Probe(SetupService setup, CancellationToken ct) =>
        TypedResults.Accepted((string?)null, new SetupJobAcceptedDto(await setup.RequestProbeAsync(ct)));

    private static async Task<Results<Accepted<SetupChainAcceptedDto>, ValidationProblem, ProblemHttpResult>> Start(
        SetupService setup, SetupStartRequest request, CancellationToken ct)
    {
        var byName = Enum.GetValues<DataSource>().ToDictionary(s => s.Name(), StringComparer.Ordinal);
        var sources = new List<DataSource>();
        foreach (var name in request.Sources ?? [])
        {
            if (name is null || !byName.TryGetValue(name, out var source) || sources.Contains(source))
            {
                return PhaseZero.Invalid("sources", "Each of musicbrainz, wikimedia, discogs at most once.");
            }

            sources.Add(source);
        }

        return await setup.StartAsync(sources, ct) switch
        {
            SetupStart.Started started => TypedResults.Accepted((string?)null, new SetupChainAcceptedDto(started.ChainId)),
            SetupStart.Invalid invalid => PhaseZero.Invalid("sources", invalid.Code),
            SetupStart.Busy => TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, title: "An import is already queued or running."),
            _ => throw new InvalidOperationException("Unknown setup start outcome."),
        };
    }

    private static async Task<Results<NoContent, ValidationProblem>> SetWikimediaContact(
        SetupService setup, SetupWikimediaContactRequest request, CancellationToken ct) =>
        await setup.SetWikimediaContactAsync(request.Contact, ct)
            ? TypedResults.NoContent()
            : PhaseZero.Invalid("contact", "An e-mail address or an https URL, at most 200 characters.");

    private static async Task<Results<NoContent, ValidationProblem>> SetAnthropicKey(SetupService setup, SetupKeyRequest request, CancellationToken ct)
    {
        if (request.Value is { Length: > Domain.Common.Secret.MaxLength }) return PhaseZero.Invalid("value", $"At most {Domain.Common.Secret.MaxLength} characters.");
        await setup.SetKeyAsync(CredentialKind.Anthropic, request.Value, ct);
        return TypedResults.NoContent();
    }

    private static async Task<Results<Accepted<SetupJobAcceptedDto>, ValidationProblem, ProblemHttpResult>> CreateAdmin(
        SetupService setup, SetupAdminAccountRequest request, CancellationToken ct) =>
        await setup.CreateAdminAsync(request.Email, request.Password, request.PasswordConfirmation, ct) switch
        {
            Application.Ops.SetupAdminRequest.Queued queued => TypedResults.Accepted((string?)null, new SetupJobAcceptedDto(queued.JobId)),
            Application.Ops.SetupAdminRequest.Invalid invalid => TypedResults.ValidationProblem(
                invalid.Errors.GroupBy(e => e.Field).ToDictionary(g => g.Key, g => g.Select(e => e.Code).ToArray())),
            Application.Ops.SetupAdminRequest.Busy => TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, title: "The account is being created.",
                extensions: new Dictionary<string, object?> { ["code"] = "admin_busy" }),
            Application.Ops.SetupAdminRequest.AlreadyCreated => TypedResults.Problem(statusCode: StatusCodes.Status409Conflict,
                title: "The first administrator exists already.", extensions: new Dictionary<string, object?> { ["code"] = "admin_exists" }),
            _ => throw new InvalidOperationException("Unknown setup admin outcome."),
        };

    private static async Task<Results<NoContent, Conflict<SetupMissingDto>>> Finish(SetupService setup, CancellationToken ct) =>
        await setup.FinishAsync(ct) is { Count: > 0 } missing ? TypedResults.Conflict(new SetupMissingDto(missing)) : TypedResults.NoContent();

    private static string PhaseName(InstallationPhase phase) => phase switch
    {
        InstallationPhase.NotStarted => "not_started",
        InstallationPhase.InProgress => "in_progress",
        _ => "completed",
    };
}
