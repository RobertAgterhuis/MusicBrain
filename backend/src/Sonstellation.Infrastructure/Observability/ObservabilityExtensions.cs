using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace Sonstellation.Infrastructure.Observability;

/// <summary>ADR 0015: OpenTelemetry traces, metrics and logs over OTLP; W3C trace context is the correlation id.</summary>
public static class ObservabilityExtensions
{
    public const string ActivitySourceName = "Sonstellation";

    public static IServiceCollection AddSonstellationObservability(this IServiceCollection services, IConfiguration configuration, string serviceName)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        // The exporter is only switched on when an endpoint is configured (standard OTEL_* variables), so tests and CI stay offline.
        var useOtlp = !string.IsNullOrWhiteSpace(configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]);

        services.AddOpenTelemetry()
            .ConfigureResource(r => r.AddService(serviceName))
            .WithTracing(t =>
            {
                t.AddSource(ActivitySourceName).AddAspNetCoreInstrumentation(o => o.RecordException = true).AddHttpClientInstrumentation();
                if (useOtlp) t.AddOtlpExporter();
            })
            .WithMetrics(m =>
            {
                m.AddMeter(ActivitySourceName).AddAspNetCoreInstrumentation().AddHttpClientInstrumentation().AddRuntimeInstrumentation();
                if (useOtlp) m.AddOtlpExporter();
            });

        services.AddLogging(l => l.AddOpenTelemetry(o =>
        {
            o.IncludeFormattedMessage = true;
            o.IncludeScopes = true;
            if (useOtlp) o.AddOtlpExporter();
        }));
        return services;
    }
}
