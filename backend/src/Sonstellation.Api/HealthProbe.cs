using System.Globalization;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Sonstellation.Application.Ops;

namespace Sonstellation.Api;

/// <summary>
/// The container's health check (<c>dotnet Sonstellation.Api.dll healthcheck</c>): the chiseled image has no shell and no curl, so the API
/// asks its own startup endpoint. Exit code 0 = started, 1 = not (ADR 0018 "Review of 4.2", C-L3).
/// </summary>
public static class HealthProbe
{
    public const string Command = "healthcheck";

    /// <summary>The startup endpoint on the port Kestrel listens on: the first of ASPNETCORE_HTTP_PORTS, else the first http address of ASPNETCORE_URLS, else 8080.</summary>
    public static Uri StartupUri(string? httpPorts, string? urls)
    {
        var port = 8080;
        var first = httpPorts?.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();
        if (first is not null && int.TryParse(first, NumberStyles.None, CultureInfo.InvariantCulture, out var declared) && declared is > 0 and < 65536)
        {
            port = declared;
        }
        else if (first is null)
        {
            var http = urls?.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .FirstOrDefault(u => u.StartsWith("http://", StringComparison.OrdinalIgnoreCase));
            var colon = http?.LastIndexOf(':') ?? -1;
            if (colon > 0 && int.TryParse(http![(colon + 1)..].TrimEnd('/'), NumberStyles.None, CultureInfo.InvariantCulture, out var fromUrl)
                && fromUrl is > 0 and < 65536)
            {
                port = fromUrl;
            }
        }

        return new Uri($"http://127.0.0.1:{port.ToString(CultureInfo.InvariantCulture)}/health/startup");
    }

    public static async Task<int> RunAsync(HttpMessageHandler handler, Uri startup, CancellationToken cancellationToken)
    {
        using var client = new HttpClient(handler, disposeHandler: false) { Timeout = TimeSpan.FromSeconds(4) };
        try
        {
            using var response = await client.GetAsync(startup, cancellationToken).ConfigureAwait(false);
            return response.IsSuccessStatusCode ? 0 : 1;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            return 1;
        }
    }
}

/// <summary>
/// Startup: the installation's phase can be read, so the <c>ops</c> schema is migrated (the worker does that at its start) and the database
/// answers. Until then the setup status is an error and the web tier must not serve the app (C-L3). Not part of readiness, which also
/// wants an imported catalogue — the very thing setup is there to do.
/// </summary>
public sealed class InstallationHealthCheck(InstallationPhaseCache phase) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            await phase.GetAsync(cancellationToken).ConfigureAwait(false);
            return HealthCheckResult.Healthy();
        }
        catch (Exception e) when (e is System.Data.Common.DbException or InvalidOperationException or TimeoutException)
        {
            return HealthCheckResult.Unhealthy("The installation cannot be read yet (database down, or the ops schema is not migrated).");
        }
    }
}
