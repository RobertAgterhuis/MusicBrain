using System.Text;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Sonstellation.Application.Ports;
using Sonstellation.Infrastructure.Admin;

namespace Sonstellation.Infrastructure.Ops;

/// <summary>
/// ADR 0018 §5: a job payload that holds a secret is encrypted with Data Protection, in the key ring the admin credentials use (ADR 0009 §4),
/// with a purpose per use (e.g. <c>setup.first-admin</c>), so a ciphertext of one purpose never decrypts as another.
/// </summary>
/// <remarks>
/// A payload holds a secret (the first admin's password), so it is never written to or read from a key ring that is unprotected at rest
/// outside Development (review 4.1, L9): both directions refuse then, even if a host was started without the start-up check.
/// </remarks>
public sealed class DataProtectionJobPayloadProtector(IDataProtectionProvider provider, DataProtectionKeyRingStatus keyRing) : IJobPayloadProtector
{
    private const string PurposePrefix = "Sonstellation.Ops.JobPayload.";

    public byte[] Protect(string purpose, string plaintext)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(purpose);
        ArgumentNullException.ThrowIfNull(plaintext);
        RequireProtectedKeyRing();
        return provider.CreateProtector(PurposePrefix + purpose).Protect(Encoding.UTF8.GetBytes(plaintext));
    }

    public string Unprotect(string purpose, byte[] ciphertext)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(purpose);
        ArgumentNullException.ThrowIfNull(ciphertext);
        RequireProtectedKeyRing();
        return Encoding.UTF8.GetString(provider.CreateProtector(PurposePrefix + purpose).Unprotect(ciphertext));
    }

    private void RequireProtectedKeyRing()
    {
        if (!keyRing.Protected && !keyRing.UnprotectedAllowed)
        {
            throw new InvalidOperationException(
                "Job payloads with secrets need a key ring protected at rest outside Development: set DataProtection__CertificatePath (ADR 0009 §4).");
        }
    }
}

/// <summary>
/// Rule disk-check-v2's input: the free bytes of the file system holding a path (statvfs on Linux, the volume on Windows), and which file
/// system that is. On Linux the identity is the device number of the mount holding the path (<c>/proc/self/mountinfo</c>), so two Docker
/// volumes on one disk are recognised as one file system; on Windows it is the volume root.
/// </summary>
public sealed class FileSystemDiskSpace : IDiskSpace
{
    private const string MountInfo = "/proc/self/mountinfo";

    public long FreeBytes(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        Directory.CreateDirectory(path);
        return new DriveInfo(Path.GetFullPath(path)).AvailableFreeSpace;
    }

    public long? TotalBytes(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        try
        {
            return new DriveInfo(Path.GetFullPath(path)).TotalSize;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    public string? FileSystemId(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var full = Path.GetFullPath(path);
        if (OperatingSystem.IsWindows()) return Path.GetPathRoot(full)?.ToUpperInvariant();
        return OperatingSystem.IsLinux() && File.Exists(MountInfo) ? MountTable.DeviceOf(File.ReadAllText(MountInfo), full) : null;
    }
}

/// <summary>Reads <c>/proc/self/mountinfo</c>: the device (<c>major:minor</c>) of the mount whose mount point is the longest prefix of a path.</summary>
public static class MountTable
{
    public static string? DeviceOf(string mountInfo, string absolutePath)
    {
        ArgumentNullException.ThrowIfNull(mountInfo);
        ArgumentException.ThrowIfNullOrWhiteSpace(absolutePath);
        string? device = null;
        var best = -1;
        foreach (var line in mountInfo.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            // "36 35 98:0 /root /mount/point options … - fstype source options"; the mount point escapes spaces as \040.
            var fields = line.Split(' ');
            if (fields.Length < 5) continue;
            var mountPoint = Unescape(fields[4]);
            if (mountPoint.Length > best && Contains(mountPoint, absolutePath))
            {
                best = mountPoint.Length;
                device = fields[2];
            }
        }

        return device;
    }

    private static bool Contains(string mountPoint, string path) =>
        mountPoint == "/" || path == mountPoint || path.StartsWith(mountPoint + "/", StringComparison.Ordinal);

    private static string Unescape(string field) => System.Text.RegularExpressions.Regex.Replace(field, @"\\([0-7]{3})",
        m => ((char)Convert.ToInt32(m.Groups[1].Value, 8)).ToString(), System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(1));
}

public static class OpsServiceCollectionExtensions
{
    /// <summary>The ops schema and the job queue (ADR 0018). Needs an <see cref="NpgsqlDataSource"/> and an <see cref="IIdGenerator"/>.</summary>
    public static IServiceCollection AddSonstellationOps(this IServiceCollection services)
    {
        services.AddDbContext<OpsDbContext>((sp, o) => o
            .UseNpgsql(sp.GetRequiredService<NpgsqlDataSource>(), n => n.MigrationsHistoryTable(OpsDbContext.MigrationsHistoryTable, OpsDbContext.Schema))
            .UseSnakeCaseNamingConvention());
        services.AddSingleton<PostgresJobQueue>();
        services.AddSingleton<IJobQueue>(sp => sp.GetRequiredService<PostgresJobQueue>());
        services.AddSingleton<IJobHistory>(sp => sp.GetRequiredService<PostgresJobQueue>());
        services.AddSingleton<IOpsStatusStore, PostgresOpsStatusStore>();
        services.AddSingleton<IInstallationStore, PostgresInstallationStore>();
        // Slice 4.9: the user list (schema access) — the API reads it for every request, the worker records invited accounts on it.
        services.AddSingleton<IAccessStore, Sonstellation.Infrastructure.Access.PostgresAccessStore>();
        return services;
    }
}
