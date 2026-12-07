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

    /// <summary>The folder a source's releases are downloaded to: <c>musicbrainz/&lt;release&gt;/</c>, <c>discogs/&lt;release&gt;/</c>, <c>wikimedia/&lt;job&gt;/</c>.</summary>
    public static string SourceFolder(DataSource source) => source switch
    {
        DataSource.MusicBrainz => "musicbrainz",
        DataSource.Discogs => "discogs",
        DataSource.Wikimedia => "wikimedia",
        _ => throw new ArgumentOutOfRangeException(nameof(source), source, null),
    };

    /// <summary>The folder of one Wikimedia download job's snapshot.</summary>
    public static string WikimediaFolder(Guid jobId) => Relative(SourceFolder(DataSource.Wikimedia), jobId.ToString("N"));

    /// <summary>
    /// Deletes a file or folder below the data folder (never the folder itself, never outside it: the path goes through <see cref="Resolve"/>).
    /// Returns whether something was deleted.
    /// </summary>
    public static bool Delete(string dataRoot, string relative)
    {
        var full = Resolve(dataRoot, relative);
        if (File.Exists(full))
        {
            File.Delete(full);
            return true;
        }

        if (!Directory.Exists(full)) return false;
        Directory.Delete(full, recursive: true);
        return true;
    }

    /// <summary>Bytes of a file, or of every file below a folder; 0 when neither exists.</summary>
    public static long SizeOf(string path) =>
        File.Exists(path) ? new FileInfo(path).Length
        : Directory.Exists(path) ? new DirectoryInfo(path).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length)
        : 0;

    /// <summary>
    /// Rule disk-check-v2: <paramref name="demand"/> against the data folder (<paramref name="dataPath"/>, where <paramref name="alreadyThere"/>
    /// bytes of the job's own files already lie) and the database disk (<paramref name="databasePath"/>, null when unknown). When both are one
    /// file system, or either identity is unknown, both shares count against that one free space. Refuses with disk_space and the numbers in
    /// the job log.
    /// </summary>
    public static void RequireSpace(IDiskSpace disk, string dataPath, string? databasePath, DiskDemand demand, long alreadyThere, string what)
    {
        var decision = Decide(disk, dataPath, databasePath, demand, alreadyThere);
        if (!decision.Allowed)
        {
            var where = decision.Disk switch
            {
                DiskVolume.Data => "the data disk",
                DiskVolume.Database => "the database disk",
                _ => databasePath is null ? "the data disk (the database disk is unknown, so its growth is counted here too)"
                    : "the disk the data folder and the database share",
            };
            throw new JobFailedException(JobErrorCodes.DiskSpace,
                $"Not enough free disk for {what}: {Gib(decision.Required)} GiB needed on {where} ({DiskCheck.Version}), {Gib(decision.Free)} GiB available.");
        }
    }

    /// <summary>Rule disk-check-v2 on the worker's own disks, without refusing: the caller decides what a refusal means (a failed job, a skipped rebuild).</summary>
    public static DiskDecision Decide(IDiskSpace disk, string dataPath, string? databasePath, DiskDemand demand, long alreadyThere)
    {
        ArgumentNullException.ThrowIfNull(disk);
        ArgumentNullException.ThrowIfNull(demand);
        var dataFree = Math.Max(0, disk.FreeBytes(dataPath));
        dataFree = dataFree > long.MaxValue - Math.Max(0, alreadyThere) ? long.MaxValue : dataFree + Math.Max(0, alreadyThere);
        long? databaseFree = databasePath is null ? null : Math.Max(0, disk.FreeBytes(databasePath));
        var shared = databasePath is not null && SameFileSystem(disk, dataPath, databasePath);
        return DiskCheck.Decide(demand, new DiskSpaces(dataFree, databaseFree, shared));
    }

    /// <summary>Whether two paths share their free space; an unknown identity counts as shared (the safe assumption).</summary>
    public static bool SameFileSystem(IDiskSpace disk, string a, string b)
    {
        ArgumentNullException.ThrowIfNull(disk);
        return disk.FileSystemId(a) is not { } first || disk.FileSystemId(b) is not { } second || string.Equals(first, second, StringComparison.Ordinal);
    }

    internal static string Gib(long bytes) => (bytes / (double)WorkerOptions.Gigabyte).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);
}
