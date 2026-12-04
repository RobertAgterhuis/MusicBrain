using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.OpenApi;
using Scalar.AspNetCore;
using Sonstellation.Api.Endpoints;
using Sonstellation.Application.Ports;
using Sonstellation.Infrastructure.Observability;
using Sonstellation.Infrastructure.Platform;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddSonstellationObservability(builder.Configuration, "sonstellation-api");
builder.Services.AddProblemDetails();
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));

// ADR 0010: OpenAPI 3.1, generated at build into contracts/openapi.json.
builder.Services.AddOpenApi("v1", o =>
{
    o.OpenApiVersion = OpenApiSpecVersion.OpenApi3_1;
    o.AddDocumentTransformer((doc, _, _) =>
    {
        doc.Info = new OpenApiInfo
        {
            Title = "Sonstellation API",
            Version = "v1",
            Description = "A visual, explorable map of the music world. The source graph is the truth: every relation carries its source, "
                + "licence, confidence and period (R-02). Phase 0: operations exist with their contracts and answer 501 until their phase.",
        };
        return Task.CompletedTask;
    });
});

// NFR-05: rate limiting on public endpoints, per client IP.
var permitPerMinute = builder.Configuration.GetValue("RateLimiting:PermitPerMinutePerIp", 300);
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy("public", ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = permitPerMinute, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
});

// NFR-04: liveness = the process runs; readiness = dependencies (database checks are added with the Postgres adapter in Phase 1).
builder.Services.AddHealthChecks().AddCheck("self", () => HealthCheckResult.Healthy(), tags: ["live"]);

// Brief §7: time, randomness and ids are injected.
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<IIdGenerator, GuidV7IdGenerator>();
builder.Services.AddSingleton<IRandomSource, SplitMixRandomSource>();

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();
app.Use(async (ctx, next) =>
{
    // NFR-05 baseline headers for an API that only serves JSON.
    var h = ctx.Response.Headers;
    h.XContentTypeOptions = "nosniff";
    h["Referrer-Policy"] = "no-referrer";
    h.ContentSecurityPolicy = "default-src 'none'; frame-ancestors 'none'";
    await next(ctx);
});
app.UseRateLimiter();

app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = c => c.Tags.Contains("live") });
app.MapHealthChecks("/health/ready", new HealthCheckOptions { Predicate = c => c.Tags.Contains("ready") || c.Tags.Contains("live") });
app.MapHealthChecks("/health/startup", new HealthCheckOptions { Predicate = c => c.Tags.Contains("live") });

app.MapOpenApi("/openapi/{documentName}.json");
if (app.Environment.IsDevelopment())
{
    app.MapScalarApiReference("/scalar", o => o.WithTitle("Sonstellation API"));
}

var api = app.MapGroup("/api/v1")
    .RequireRateLimiting("public")
    .ProducesProblem(StatusCodes.Status429TooManyRequests)
    .ProducesProblem(StatusCodes.Status501NotImplemented);
api.MapCatalog();
api.MapDiscovery();
api.MapPersonal();

app.Run();

/// <summary>Entry point; partial so the integration tests can host it with WebApplicationFactory.</summary>
public partial class Program;
