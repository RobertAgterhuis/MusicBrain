using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Sonstellation.Application.Ports;

namespace Sonstellation.Infrastructure.Admin;

/// <summary>Whether the Data Protection key ring is protected at rest, and whether an unprotected one is allowed here (Development only).</summary>
public sealed record DataProtectionKeyRingStatus(bool Protected, bool UnprotectedAllowed);

public static class AdminServiceCollectionExtensions
{
    /// <summary>
    /// FR-110 / ADR 0009 §4: admin stores and Data Protection with its key ring in <c>admin.data_protection_key</c>. Returns whether the key ring
    /// is protected at rest; without a certificate that is only allowed in Development (the caller logs a warning).
    /// </summary>
    public static bool AddSonstellationAdmin(this IServiceCollection services, IConfiguration configuration, bool requireProtectedKeyRing, bool persistKeyRing = true)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        services.AddDbContext<AdminDbContext>((sp, o) => o
            .UseNpgsql(sp.GetRequiredService<NpgsqlDataSource>(),
                n => n.MigrationsHistoryTable(AdminDbContext.MigrationsHistoryTable, AdminDbContext.Schema))
            .UseSnakeCaseNamingConvention());
        services.AddScoped<IAdminStore, PostgresAdminStore>();
        services.AddScoped<ICredentialStore, DataProtectionCredentialStore>();
        services.AddScoped<IAccountDeletionStore, PostgresAccountDeletionStore>();
        return services.AddSonstellationDataProtection(configuration, requireProtectedKeyRing, persistKeyRing);
    }

    /// <summary>
    /// Data Protection with the key ring in <c>admin.data_protection_key</c> (ADR 0009 §4); shared by the API and the worker (ADR 0018 §5), which
    /// must read the same keys. Needs <see cref="AdminDbContext"/> registered. Returns whether the key ring is protected at rest.
    /// </summary>
    public static bool AddSonstellationDataProtection(this IServiceCollection services, IConfiguration configuration, bool requireProtectedKeyRing, bool persistKeyRing = true)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var dataProtection = services.AddDataProtection().SetApplicationName(ApplicationName);
        // ADR 0018 §5: job payloads are protected with the same key ring, so the protector exists exactly where the key ring does.
        services.AddSingleton<Sonstellation.Application.Ports.IJobPayloadProtector, Sonstellation.Infrastructure.Ops.DataProtectionJobPayloadProtector>();
        // The build-time OpenAPI generator starts the host without a database; it never protects anything.
        if (!persistKeyRing)
        {
            services.AddSingleton(new DataProtectionKeyRingStatus(Protected: false, UnprotectedAllowed: !requireProtectedKeyRing));
            return false;
        }

        dataProtection.PersistKeysToDbContext<AdminDbContext>();
        var certificatePath = configuration["DataProtection:CertificatePath"];
        if (!string.IsNullOrWhiteSpace(certificatePath))
        {
            // Path and password come from the environment (ADR 0009 §2); the password is never logged.
            dataProtection.ProtectKeysWithCertificate(
                X509CertificateLoader.LoadPkcs12FromFile(certificatePath, configuration["DataProtection:CertificatePassword"]));
            services.AddSingleton(new DataProtectionKeyRingStatus(Protected: true, UnprotectedAllowed: !requireProtectedKeyRing));
            return true;
        }

        if (requireProtectedKeyRing)
        {
            throw new InvalidOperationException(
                "Set DataProtection__CertificatePath (and DataProtection__CertificatePassword) in the environment: the Data Protection key ring is "
                + "only stored unprotected in Development (ADR 0009 §4).");
        }

        services.AddSingleton(new DataProtectionKeyRingStatus(Protected: false, UnprotectedAllowed: true));
        return false;
    }

    /// <summary>The Data Protection application name: the API and the worker must use the same one to read each other's payloads (ADR 0018 §5).</summary>
    public const string ApplicationName = "Sonstellation";
}
