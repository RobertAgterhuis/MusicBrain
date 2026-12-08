using System.Collections.Concurrent;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Access;
using Sonstellation.Domain.Admin;
using Sonstellation.Domain.Personal;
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

    /// <summary>
    /// Slice 4.9: the user list is the gate, and most tests here are about something else. So this host puts every caller it has not seen
    /// on the list as an active User at their first request — the real store then answers as in production — except the
    /// subjects named here: those are strangers until a test lists them itself (<see cref="AccessApiTests"/> is where the gate is tested).
    /// </summary>
    public ConcurrentDictionary<string, bool> Strangers { get; } = new(StringComparer.Ordinal);

    /// <summary>A subject nobody else uses, never listed by this host.</summary>
    public string Stranger(string prefix = "stranger")
    {
        var subject = $"{prefix}-{Guid.NewGuid():N}";
        Strangers[subject] = true;
        return subject;
    }

    public Sonstellation.Application.Ports.IAccessStore AccessStore => Services.GetServices<Sonstellation.Application.Ports.IAccessStore>()
        .OfType<AutoListingAccessStore>().Single().Inner;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("ConnectionStrings:Sonstellation", Database.ConnectionString);
        builder.ConfigureLogging(l => l.AddProvider(new CapturingLoggerProvider(Logs)).SetMinimumLevel(LogLevel.Trace));
        builder.ConfigureServices(services =>
        {
            services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, o =>
            {
                // No metadata endpoint in tests: the issuer and its signing key are given directly.
                var configuration = new OpenIdConnectConfiguration { Issuer = TestTokens.Issuer };
                configuration.SigningKeys.Add(TestTokens.Key);
                o.Configuration = configuration;
                o.TokenValidationParameters.ValidIssuer = TestTokens.Issuer;
                o.TokenValidationParameters.IssuerSigningKey = TestTokens.Key;
            });
            services.AddSingleton<Sonstellation.Infrastructure.Access.PostgresAccessStore>();
            services.AddSingleton<Sonstellation.Application.Ports.IAccessStore>(sp => new AutoListingAccessStore(
                sp.GetRequiredService<Sonstellation.Infrastructure.Access.PostgresAccessStore>(), sp.GetRequiredService<Npgsql.NpgsqlDataSource>(), Strangers));
        });
    }

    async Task IAsyncLifetime.DisposeAsync()
    {
        await base.DisposeAsync();
        await Database.DisposeAsync();
    }
}

internal static class ApiClients
{
    /// <summary>A client of somebody on the user list with the User role: what reading the catalogue takes since slice 4.9.</summary>
    public static HttpClient CreateReader(this WebApplicationFactory<Program> factory, string subject = "catalogue-reader")
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", TestTokens.User(subject));
        return client;
    }
}

/// <summary>See <see cref="ApiFactory.Strangers"/>: lists an unknown caller as an invitation bound by their subject, then lets the real store answer.</summary>
internal sealed class AutoListingAccessStore(
    Sonstellation.Infrastructure.Access.PostgresAccessStore inner, Npgsql.NpgsqlDataSource dataSource, ConcurrentDictionary<string, bool> strangers)
    : Sonstellation.Application.Ports.IAccessStore
{
    public Sonstellation.Infrastructure.Access.PostgresAccessStore Inner => inner;

    public async Task<UserEntry?> FindForCallerAsync(OidcIdentity identity, bool includeUnboundSubject, CancellationToken cancellationToken)
    {
        if (await inner.FindForCallerAsync(identity, includeUnboundSubject, cancellationToken) is { } found) return found;
        if (strangers.ContainsKey(identity.Subject)) return null;
        // Active at once and without an audit row: the audit trails the other tests read hold only what they did themselves.
        await using (var insert = dataSource.CreateCommand("""
            INSERT INTO access.user_entry (id, status, role, issuer, subject, account, invited_by, created_at, activated_at)
            VALUES (gen_random_uuid(), 'active', 'user', @issuer, @subject, 'none', 'test host', now(), now())
            ON CONFLICT DO NOTHING
            """))
        {
            insert.Parameters.AddWithValue("issuer", identity.Issuer);
            insert.Parameters.AddWithValue("subject", identity.Subject);
            await insert.ExecuteNonQueryAsync(cancellationToken);
        }

        return await inner.FindForCallerAsync(identity, includeUnboundSubject, cancellationToken);
    }

    public Task<UserEntry?> ActivateBySubjectAsync(OidcIdentity identity, DateTimeOffset at, AuditEntry audit, CancellationToken cancellationToken) =>
        inner.ActivateBySubjectAsync(identity, at, audit, cancellationToken);

    public Task<UserEntry?> BindByAddressAsync(string address, OidcIdentity identity, DateTimeOffset at, AuditEntry audit, CancellationToken cancellationToken) =>
        inner.BindByAddressAsync(address, identity, at, audit, cancellationToken);

    public Task<IReadOnlyList<UserEntry>> ListAsync(CancellationToken cancellationToken) => inner.ListAsync(cancellationToken);

    public Task<UserEntry?> GetAsync(Guid id, CancellationToken cancellationToken) => inner.GetAsync(id, cancellationToken);

    public Task<UserEntry?> AddAsync(UserEntry entry, AuditEntry audit, CancellationToken cancellationToken) => inner.AddAsync(entry, audit, cancellationToken);

    public Task<EntryChangeResult> ChangeAsync(Guid id, bool remove, Func<UserEntry, int, EntryChangePlan> decide, CancellationToken cancellationToken) =>
        inner.ChangeAsync(id, remove, decide, cancellationToken);

    public Task<GuardVerdict> RemoveOwnAsync(OidcIdentity identity, CancellationToken cancellationToken) => inner.RemoveOwnAsync(identity, cancellationToken);

    public Task<GuardVerdict> CheckLeavingAsync(OidcIdentity identity, CancellationToken cancellationToken) => inner.CheckLeavingAsync(identity, cancellationToken);

    public Task<bool> MarkAccountPendingAsync(Guid id, AuditEntry audit, CancellationToken cancellationToken) => inner.MarkAccountPendingAsync(id, audit, cancellationToken);

    public Task<AccountRecorded> RecordAccountAsync(Guid id, string subject, AccountState state, CancellationToken cancellationToken) =>
        inner.RecordAccountAsync(id, subject, state, cancellationToken);

    public Task RecordAccountFailureAsync(Guid id, string errorCode, CancellationToken cancellationToken) => inner.RecordAccountFailureAsync(id, errorCode, cancellationToken);

    public Task<AddressRecorded> RecordAddressAsync(Guid id, string address, string recordedBy, DateTimeOffset at, CancellationToken cancellationToken) =>
        inner.RecordAddressAsync(id, address, recordedBy, at, cancellationToken);

    public Task<bool> FoldDuplicateInvitationAsync(Guid invitationId, string subject, string address, string foldedBy, DateTimeOffset at, CancellationToken cancellationToken) =>
        inner.FoldDuplicateInvitationAsync(invitationId, subject, address, foldedBy, at, cancellationToken);

    public Task<UserEntry> EnsureListedAsync(string? email, string subject, AccessRole role, string listedBy, Guid newId, DateTimeOffset at, CancellationToken cancellationToken) =>
        inner.EnsureListedAsync(email, subject, role, listedBy, newId, at, cancellationToken);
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
