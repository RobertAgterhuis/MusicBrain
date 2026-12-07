using Sonstellation.Application.Ports;

namespace Sonstellation.Infrastructure.Ingest.Jobs;

/// <summary>
/// The worker's disks as the admin screen shows them (slices 4.3, 4.4): free and total bytes of the data folder and, when
/// <c>Worker__DatabaseDiskPath</c> is set, of the database's disk; whether both are one file system (unknown counts as one, like rule
/// disk-check-v2); and whether the kernel is the one of Docker Desktop or WSL 2, whose virtual disk reports its own free space, not the host
/// drive's (ADR 0018, review 4.1 M3).
/// </summary>
public sealed class WorkerDiskProbe(WorkerOptions options, IDiskSpace disk, Func<string?>? kernelRelease = null) : IWorkerDiskProbe
{
    private const string KernelReleasePath = "/proc/sys/kernel/osrelease";

    public DiskProbe Probe(DateTimeOffset at)
    {
        var data = options.DataRoot;
        var database = options.DatabaseDiskPath;
        return new DiskProbe(at, Math.Max(0, disk.FreeBytes(data)), disk.TotalBytes(data),
            database is null ? null : Math.Max(0, disk.FreeBytes(database)), database is null ? null : disk.TotalBytes(database),
            database is null || DataPaths.SameFileSystem(disk, data, database),
            IsVirtualDiskKernel((kernelRelease ?? ReadKernelRelease)()));
    }

    /// <summary>Docker Desktop on Windows runs the WSL 2 kernel (<c>…-microsoft-standard-WSL2</c>); on macOS a LinuxKit kernel (<c>…-linuxkit</c>).</summary>
    public static bool IsVirtualDiskKernel(string? release) =>
        release is not null && (release.Contains("microsoft", StringComparison.OrdinalIgnoreCase) || release.Contains("linuxkit", StringComparison.OrdinalIgnoreCase));

    private static string? ReadKernelRelease()
    {
        try
        {
            return OperatingSystem.IsLinux() && File.Exists(KernelReleasePath) ? File.ReadAllText(KernelReleasePath).Trim() : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
