using System.Collections.Concurrent;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Sonstellation.Infrastructure.Admin;
using Sonstellation.Infrastructure.Ingest.MusicBrainz;
using Sonstellation.Infrastructure.Ingest.Wikimedia;

namespace Sonstellation.Integration.Tests;

/// <summary>
/// The real API on a throwaway Postgres (Testcontainers) with the MusicBrainz fixture, the synthetic Wikimedia snapshot and the synthetic Discogs releases imported, the admin
/// schema migrated, tokens validated against <see cref="TestTokens"/> and every log line captured (to prove secrets never reach a log).
/// </summary>
public sealed class ApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public CatalogDatabase Database { get; } = new();

    public async Task InitializeAsync()
    {
        await Database.InitializeAsync();
        await Database.Services.GetRequiredService<MusicBrainzPipeline>().RunAsync(FixturePath.MusicBrainz, CancellationToken.None);
        await Database.Services.GetRequiredService<WikimediaPipeline>().RunAsync(FixturePath.Wikimedia, CancellationToken.None);
        await Database.Services.GetRequiredService<Sonstellation.Infrastructure.Ingest.Discogs.DiscogsPipeline>().RunAsync(FixturePath.Discogs, CancellationToken.None);
        await using var scope = Database.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<AdminDbContext>().Database.MigrateAsync();
        await scope.ServiceProvider.GetRequiredService<Sonstellation.Infrastructure.Personal.PersonalDbContext>().Database.MigrateAsync();
        await scope.ServiceProvider.GetRequiredService<Sonstellation.Infrastructure.Ops.OpsDbContext>().Database.MigrateAsync();
    }

    public ConcurrentQueue<string> Logs { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("ConnectionStrings:Sonstellation", Database.ConnectionString);
        builder.ConfigureLogging(l => l.AddProvider(new CapturingLoggerProvider(Logs)).SetMinimumLevel(LogLevel.Trace));
        builder.ConfigureServices(services => services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, o =>
        {
            // No metadata endpoint in tests: the issuer and its signing key are given directly.
            var configuration = new OpenIdConnectConfiguration { Issuer = TestTokens.Issuer };
            configuration.SigningKeys.Add(TestTokens.Key);
            o.Configuration = configuration;
            o.TokenValidationParameters.ValidIssuer = TestTokens.Issuer;
            o.TokenValidationParameters.IssuerSigningKey = TestTokens.Key;
        }));
    }

    async Task IAsyncLifetime.DisposeAsync()
    {
        await base.DisposeAsync();
        await Database.DisposeAsync();
    }
}

internal sealed class CapturingLoggerProvider(ConcurrentQueue<string> lines) : ILoggerProvider
{
    public ILogger CreateLogger(string categoryName) => new Logger(categoryName, lines);

    public void Dispose() { }

    private sealed class Logger(string category, ConcurrentQueue<string> lines) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            var structured = state is IEnumerable<KeyValuePair<string, object?>> pairs ? string.Join(";", pairs.Select(p => $"{p.Key}={p.Value}")) : "";
            lines.Enqueue($"{category}|{formatter(state, exception)}|{structured}|{exception}");
        }
    }
}
