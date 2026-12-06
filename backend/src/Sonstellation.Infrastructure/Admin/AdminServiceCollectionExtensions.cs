using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Sonstellation.Application.Ports;

namespace Sonstellation.Infrastructure.Admin;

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
        var dataProtection = services.AddDataProtection().SetApplicationName("Sonstellation");
        // The build-time OpenAPI generator starts the host without a database; it never protects anything.
        if (!persistKeyRing) return false;
        dataProtection.PersistKeysToDbContext<AdminDbContext>();
        var certificatePath = configuration["DataProtection:CertificatePath"];
        if (!string.IsNullOrWhiteSpace(certificatePath))
        {
            // Path and password come from the environment (ADR 0009 §2); the password is never logged.
            dataProtection.ProtectKeysWithCertificate(
                X509CertificateLoader.LoadPkcs12FromFile(certificatePath, configuration["DataProtection:CertificatePassword"]));
            return true;
        }

        if (requireProtectedKeyRing)
        {
            throw new InvalidOperationException(
                "Set DataProtection__CertificatePath (and DataProtection__CertificatePassword) in the environment: the Data Protection key ring is "
                + "only stored unprotected in Development (ADR 0009 §4).");
        }

        return false;
    }
}
