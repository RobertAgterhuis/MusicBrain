using Sonstellation.Application.Ports;
using Sonstellation.Domain.Ops;

namespace Sonstellation.Infrastructure.Ingest.Jobs;

/// <summary>Paths below the worker's data folder. A relative path from a job row is resolved and must stay inside the folder.</summary>
public static class DataPaths
{
    public static string Resolve(string dataRoot, string relative)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataRoot);
        ArgumentNullException.ThrowIfNull(relative);
        var root = Path.GetFullPath(dataRoot);
        var full = Path.GetFullPath(Path.Combine(root, relative));
        var inside = full.StartsWith(Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar, StringComparison.Ordinal);
        return !Path.IsPathRooted(relative) && inside ? full
            : throw new JobFailedException(JobErrorCodes.ConfigurationMissing, "The job names a path outside the worker's data folder.");
    }

    /// <summary>The relative form stored in a job result: forward slashes, whatever the platform.</summary>
    public static string Relative(params string[] parts) => string.Join('/', parts);

    /// <summary>Bytes of a file, or of every file below a folder; 0 when neither exists.</summary>
    public static long SizeOf(string path) =>
        File.Exists(path) ? new FileInfo(path).Length
        : Directory.Exists(path) ? new DirectoryInfo(path).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length)
        : 0;

    /// <summary>Rule disk-check-v1 on the file system of <paramref name="path"/>; refuses with disk_space and the numbers in the job log.</summary>
    public static void RequireSpace(IDiskSpace disk, string path, long estimateBytes, long alreadyThere, string what)
    {
        ArgumentNullException.ThrowIfNull(disk);
        var decision = DiskCheck.Decide(Math.Max(0, estimateBytes), Math.Max(0, disk.FreeBytes(path)) + Math.Max(0, alreadyThere));
        if (!decision.Allowed)
        {
            throw new JobFailedException(JobErrorCodes.DiskSpace,
                $"Not enough free disk for {what}: {Gib(decision.Required)} GiB needed (estimate × 2.5, {DiskCheck.Version}), {Gib(decision.Free)} GiB available.");
        }
    }

    internal static string Gib(long bytes) => (bytes / (double)WorkerOptions.Gigabyte).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);
}
