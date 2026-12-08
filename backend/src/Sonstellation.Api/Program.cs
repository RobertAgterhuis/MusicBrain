using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using System.Net;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.OpenApi;
using Scalar.AspNetCore;
using Sonstellation.Api.Authorization;
using Sonstellation.Api.Endpoints;
using Sonstellation.Application.Ports;
using Sonstellation.Infrastructure.Admin;
using Sonstellation.Infrastructure.Catalog;
using Sonstellation.Infrastructure.Narration;
using Sonstellation.Infrastructure.Observability;
using Sonstellation.Infrastructure.Ops;
using Sonstellation.Infrastructure.Platform;

// The container's health check: `dotnet Sonstellation.Api.dll healthcheck` asks the running API whether it has started (C-L3).
if (args is [Sonstellation.Api.HealthProbe.Command])
{
    using var probeHandler = new SocketsHttpHandler();
    return await Sonstellation.Api.HealthProbe.RunAsync(
        probeHandler,
        Sonstellation.Api.HealthProbe.StartupUri(Environment.GetEnvironmentVariable("ASPNETCORE_HTTP_PORTS"), Environment.GetEnvironmentVariable("ASPNETCORE_URLS")),
        CancellationToken.None);
}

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
    // Query/path integers: the generator describes them as integer-or-numeric-string, and JSON Schema's minimum/maximum do not apply to
    // the string branch, so "limit=0" looked valid (Schemathesis ST202). On the wire a query value is text either way; state it as an
    // integer so the bounds hold for every client generator.
    o.AddOperationTransformer((operation, _, _) =>
    {
        foreach (var parameter in operation.Parameters ?? [])
        {
            if (parameter.Schema is OpenApiSchema { Type: { } type } schema
                && type.HasFlag(JsonSchemaType.Integer) && type.HasFlag(JsonSchemaType.String))
            {
                schema.Type = type & ~JsonSchemaType.String;
                schema.Pattern = null;
            }
        }

        return Task.CompletedTask;
    });
});

// NFR-05: the client IP for rate limiting. X-Forwarded-For is only trusted from the configured proxy networks (e.g. the BFF's container
// network); from anyone else it is ignored, so a caller cannot pick its own partition, and the BFF does not put every user in one partition.
builder.Services.Configure<ForwardedHeadersOptions>(o =>
{
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    o.ForwardLimit = 1;
    foreach (var cidr in builder.Configuration.GetSection("ForwardedHeaders:KnownNetworks").Get<string[]>() ?? [])
    {
        o.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(cidr));
    }
});

// NFR-05: rate limiting on public endpoints, per client IP.
var permitPerMinute = builder.Configuration.GetValue("RateLimiting:PermitPerMinutePerIp", 300);
var sharedPermitPerMinute = builder.Configuration.GetValue("RateLimiting:SharedPermitPerMinutePerIp", 60);
var queryPermitPerMinute = builder.Configuration.GetValue("RateLimiting:QueryPermitPerMinutePerIp", 20);
var vaultImportPermitPerMinute = builder.Configuration.GetValue("RateLimiting:VaultImportPermitPerMinutePerUser", 5);
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy("public", ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = permitPerMinute, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    // D-41: a shared map is an anonymous read with a bounded but real graph expansion; it gets its own, tighter window.
    o.AddPolicy(SharedRateLimit.Policy, ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = sharedPermitPerMinute, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    // FR-080: questions and edited queries run real database work; per address, and per /64 for IPv6 (security review 3.7, H1).
    o.AddPolicy(QueryRateLimit.Policy, ctx => RateLimitPartition.GetFixedWindowLimiter(
        ClientNetwork.Of(ctx.Connection.RemoteIpAddress),
        _ => new FixedWindowRateLimiterOptions { PermitLimit = queryPermitPerMinute, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    // FR-097: a vault import unpacks and compares up to 250 notes; per signed-in user (security review 3.10, M1).
    o.AddPolicy(VaultImportRateLimit.Policy, ctx => RateLimitPartition.GetFixedWindowLimiter(
        VaultImportRateLimit.Partition(ctx),
        _ => new FixedWindowRateLimiterOptions { PermitLimit = vaultImportPermitPerMinute, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
});

// NFR-04: liveness = the process runs; readiness = dependencies (database checks are added with the Postgres adapter in Phase 1).
builder.Services.AddHealthChecks().AddCheck("self", () => HealthCheckResult.Healthy(), tags: ["live"]);

// ADR 0002 / ADR 0009: the catalog connection string comes from the environment (ConnectionStrings__Sonstellation).
// The build-time OpenAPI generator (GetDocument.Insider) starts the host without an environment; it never opens a connection.
var isOpenApiGeneration = System.Reflection.Assembly.GetEntryAssembly()?.GetName().Name == "GetDocument.Insider";
builder.Services.AddSonstellationCatalogReads(builder.Configuration.GetConnectionString("Sonstellation")
    ?? (isOpenApiGeneration ? "Host=openapi-generation-placeholder"
        : throw new InvalidOperationException("Set ConnectionStrings__Sonstellation in the environment (ADR 0009).")));

builder.Services.AddSingleton(new LicensingSettings(builder.Configuration.GetValue("Licensing:CommercialMode", false)));
// FR-096: exported notes link back to the web tier. Development falls back to the local Next.js port; elsewhere it must be set, or exported
// notes would point at localhost (security review of slice 3.5).
var sitePublicUrl = builder.Configuration["Site:PublicUrl"]
    ?? (builder.Environment.IsDevelopment() || isOpenApiGeneration ? "http://localhost:3000"
        : throw new InvalidOperationException("Set Site__PublicUrl to the public address of the web tier (FR-096)."));
builder.Services.AddSingleton(new SiteSettings(new Uri(sitePublicUrl, UriKind.Absolute)));

// Brief §7: time, randomness and ids are injected.
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<IIdGenerator, GuidV7IdGenerator>();
builder.Services.AddSingleton<IRandomSource, SplitMixRandomSource>();
builder.Services.AddSingleton<Sonstellation.Application.Paths.PathFinder>();
builder.Services.AddSingleton<Sonstellation.Application.Exploration.SurpriseFinder>();
builder.Services.AddSingleton<Sonstellation.Application.Exploration.CatalogStatsReader>();
// Slice 4.0l: answers of the deterministic catalogue reads, per data version; Caching__Enabled=false measures cold (k6).
var cacheSizeMegabytes = builder.Configuration.GetValue("Caching:SizeLimitMegabytes", 64);
if (cacheSizeMegabytes is < 1 or > 4096) throw new InvalidOperationException("Caching__SizeLimitMegabytes must be between 1 and 4096.");
builder.Services.AddSingleton(new Sonstellation.Api.Caching.ResultCacheOptions(builder.Configuration.GetValue("Caching:Enabled", true), cacheSizeMegabytes));
builder.Services.AddSingleton<Sonstellation.Api.Caching.ResultCache>();

// ADR 0004: resource server for Keycloak (or any OIDC provider) access tokens; FR-110 admin settings behind the AdminOnly policy.
var authorityConfigured = builder.Services.AddSonstellationAuthentication(builder.Configuration, builder.Environment.IsDevelopment());
var keyRingProtected = builder.Services.AddSonstellationAdmin(builder.Configuration, requireProtectedKeyRing: !builder.Environment.IsDevelopment() && !isOpenApiGeneration,
    persistKeyRing: !isOpenApiGeneration);
builder.Services.AddScoped<Sonstellation.Application.Admin.AdminService>();
// D-50 / ADR 0018: the worker's job queue; the API enqueues and reads, only the worker moves a job.
builder.Services.AddSonstellationOps();
builder.Services.AddScoped<Sonstellation.Application.Ops.JobService>();
// D-60: the screen "Users and rights".
builder.Services.AddScoped<Sonstellation.Application.Access.UserAdministrationService>();
// D-49 / D-52: first-run setup, only while not completed and only to a local client (rule setup-access-v3).
builder.Services.AddScoped<Sonstellation.Application.Ops.SetupService>();
builder.Services.AddSingleton<Sonstellation.Application.Ops.InstallationPhaseCache>();
// D-56: which sources are still being added after setup was finished (names only, for every visitor).
builder.Services.AddSingleton<Sonstellation.Application.Ops.DataAdditionsReader>();
builder.Services.AddSingleton<SetupHostRefusals>();
builder.Services.AddHealthChecks().AddCheck<Sonstellation.Api.InstallationHealthCheck>("installation", tags: ["startup"]);
builder.Services.AddSingleton(SetupNetworks.FromConfiguration(builder.Configuration));
// Slices 4.3 and 4.4: source data updates and database maintenance on the admin screen.
builder.Services.AddScoped<Sonstellation.Application.Ops.DataUpdateService>();
builder.Services.AddScoped<Sonstellation.Application.Ops.DatabaseStatusService>();

// FR-090 / NFR-05: the personal layer, owner-scoped in the application layer and by forced row-level security (PersonalSession).
Sonstellation.Infrastructure.Personal.PersonalServiceCollectionExtensions.AddSonstellationPersonal(builder.Services);
builder.Services.AddScoped<Sonstellation.Application.Personal.PersonalAccountService>();
builder.Services.AddScoped<Sonstellation.Application.Personal.PersonalMapService>();
builder.Services.AddScoped<Sonstellation.Application.Personal.PlaylistService>();
builder.Services.AddScoped<Sonstellation.Application.Personal.VaultImportService>();
builder.Services.AddScoped<Sonstellation.Application.Personal.PersonalNoteService>();
builder.Services.AddScoped<Sonstellation.Application.Personal.PersonalMarkService>();
builder.Services.AddScoped<Sonstellation.Application.Personal.PersonalConsentService>();
// D-57: a user's own AI key, cap and usage.
builder.Services.AddScoped<Sonstellation.Application.Personal.OwnAiService>();
builder.Services.AddScoped<Sonstellation.Application.Narration.IPersonalNarrationSource, Sonstellation.Application.Personal.PersonalNarrationSource>();
builder.Services.AddScoped<Sonstellation.Application.Personal.PersonalDataService>();
builder.Services.AddScoped<Sonstellation.Application.Query.QueryService>();
builder.Services.AddScoped<Sonstellation.Application.Personal.TrailRetentionJob>();
builder.Services.AddSingleton<Sonstellation.Application.Ports.ISecretGenerator, Sonstellation.Infrastructure.Platform.CryptoSecretGenerator>();
// NFR-06 / D-38: daily trail retention (not while the build-time OpenAPI generator starts the host).
if (!isOpenApiGeneration) builder.Services.AddHostedService<Sonstellation.Api.Endpoints.TrailRetentionWorker>();

// FR-052 / ADR 0007: narration (model adapters, cache, ledger). D-57: every model call runs on the asker's own key and is charged to
// the asker; there is no anonymous AI bucket (and no Narration__ClientBucketKey) any more.
builder.Services.AddSonstellationNarration(builder.Configuration);

var app = builder.Build();

if (!isOpenApiGeneration)
{
    var startup = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Sonstellation.Api.Startup");
    if (!authorityConfigured) StartupLog.NoAuthority(startup);
    if (!keyRingProtected) StartupLog.UnprotectedKeyRing(startup);
}

app.Use((ctx, next) =>
{
    // ForwardedHeadersMiddleware applies X-Forwarded-For when the peer address is unknown (Unix sockets, in-memory hosts); an unknown peer
    // is never a trusted proxy, so its forwarding headers are dropped.
    if (ctx.Connection.RemoteIpAddress is null)
    {
        ctx.Request.Headers.Remove("X-Forwarded-For");
        ctx.Request.Headers.Remove("X-Forwarded-Proto");
    }

    return next(ctx);
});
app.UseForwardedHeaders();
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
// Authentication first, so a policy can partition per signed-in user (vault import); authentication never refuses a request itself.
app.UseAuthentication();
app.UseRateLimiter();
app.UseAuthorization();

// D-60 / D-64 (ADR 0021): the user list is the gate, also for the catalogue. Open is only what says so, with its reason; an endpoint that
// names neither a right nor a reason is refused by the fallback policy.
const string healthIsOpen = "Health: container probes and the web tier's start-up wait carry no token; the answer names no data.";
app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = c => c.Tags.Contains("live") }).Open(healthIsOpen);
app.MapHealthChecks("/health/ready", new HealthCheckOptions { Predicate = c => c.Tags.Contains("ready") || c.Tags.Contains("live") }).Open(healthIsOpen);
// Startup = the process runs and the installation can be read (the ops schema is migrated): what the container's health check asks, and
// what the web container waits for (C-L3).
app.MapHealthChecks("/health/startup", new HealthCheckOptions { Predicate = c => c.Tags.Contains("startup") || c.Tags.Contains("live") })
    .Open(healthIsOpen);

if (app.Environment.IsDevelopment())
{
    const string developmentOnly = "Development only: the contract browser on a developer's own computer.";
    app.MapOpenApi("/openapi/{documentName}.json").Open(developmentOnly);
    app.MapScalarApiReference("/scalar", o => o.WithTitle("Sonstellation API")).Open(developmentOnly);
}

// Outside Development the contract is not served at all: it is the committed contracts/openapi.json, generated at build time.

var api = app.MapGroup("/api/v1")
    .RequireRateLimiting("public")
    .ProducesProblem(StatusCodes.Status429TooManyRequests)
    .ProducesProblem(StatusCodes.Status501NotImplemented)
    .MapAccessDenied();
var catalogue = api.MapGroup("").RequireRight(Sonstellation.Domain.Access.AccessRight.UseApp)
    .ProducesProblem(StatusCodes.Status401Unauthorized)
    .ProducesProblem(StatusCodes.Status403Forbidden);
catalogue.MapCatalog();
catalogue.MapDiscovery();
api.MapAccess();
api.MapPersonal();
api.MapShared();
api.MapAdmin();
api.MapSetup();

await app.RunAsync();
return 0;

/// <summary>Entry point; partial so the integration tests can host it with WebApplicationFactory.</summary>
public partial class Program;

internal static partial class StartupLog
{
    [LoggerMessage(Level = LogLevel.Warning, Message = "Authentication__Authority is not set: admin endpoints reject every token (ADR 0004).")]
    public static partial void NoAuthority(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Data Protection key ring is not protected at rest (no DataProtection__CertificatePath); development only (ADR 0009 §4).")]
    public static partial void UnprotectedKeyRing(ILogger logger);
}
