using System.Text;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Sonstellation.Application.Ports;

namespace Sonstellation.Infrastructure.Ops;

/// <summary>
/// ADR 0018 §5: a job payload that holds a secret is encrypted with Data Protection, in the key ring the admin credentials use (ADR 0009 §4),
/// with a purpose per use (e.g. <c>setup.first-admin</c>), so a ciphertext of one purpose never decrypts as another.
/// </summary>
public sealed class DataProtectionJobPayloadProtector(IDataProtectionProvider provider) : IJobPayloadProtector
{
    private const string PurposePrefix = "Sonstellation.Ops.JobPayload.";

    public byte[] Protect(string purpose, string plaintext)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(purpose);
        ArgumentNullException.ThrowIfNull(plaintext);
        return provider.CreateProtector(PurposePrefix + purpose).Protect(Encoding.UTF8.GetBytes(plaintext));
    }

    public string Unprotect(string purpose, byte[] ciphertext)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(purpose);
        ArgumentNullException.ThrowIfNull(ciphertext);
        return Encoding.UTF8.GetString(provider.CreateProtector(PurposePrefix + purpose).Unprotect(ciphertext));
    }
}

/// <summary>Rule disk-check-v1's input: the free bytes of the file system holding a path (statvfs on Linux, the volume on Windows).</summary>
public sealed class FileSystemDiskSpace : IDiskSpace
{
    public long FreeBytes(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        Directory.CreateDirectory(path);
        return new DriveInfo(Path.GetFullPath(path)).AvailableFreeSpace;
    }
}

public static class OpsServiceCollectionExtensions
{
    /// <summary>The ops schema and the job queue (ADR 0018). Needs an <see cref="NpgsqlDataSource"/> and an <see cref="IIdGenerator"/>.</summary>
    public static IServiceCollection AddSonstellationOps(this IServiceCollection services)
    {
        services.AddDbContext<OpsDbContext>((sp, o) => o
            .UseNpgsql(sp.GetRequiredService<NpgsqlDataSource>(), n => n.MigrationsHistoryTable(OpsDbContext.MigrationsHistoryTable, OpsDbContext.Schema))
            .UseSnakeCaseNamingConvention());
        services.AddSingleton<IJobQueue, PostgresJobQueue>();
        services.AddSingleton<IJobPayloadProtector, DataProtectionJobPayloadProtector>();
        return services;
    }
}
