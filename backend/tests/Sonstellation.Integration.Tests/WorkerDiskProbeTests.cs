using Sonstellation.Application.Ports;
using Sonstellation.Infrastructure.Ingest.Jobs;
using Sonstellation.Infrastructure.Ops;

namespace Sonstellation.Integration.Tests;

/// <summary>Slices 4.3 and 4.4: what the worker reports about its disks for the admin screen.</summary>
public sealed class WorkerDiskProbeTests
{
    private static readonly DateTimeOffset At = new(2026, 12, 9, 6, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Without_a_database_path_only_the_data_disk_is_reported_and_it_counts_as_shared()
    {
        var probe = new WorkerDiskProbe(new WorkerOptions { DataRoot = "/data" }, new Disk(path => ("fs-a", 100, 1000)), () => null).Probe(At);

        Assert.Equal(new DiskProbe(At, 100, 1000, null, null, true, false), probe);
    }

    [Fact]
    public void Two_file_systems_are_reported_apart_and_a_negative_free_count_is_zero()
    {
        var options = new WorkerOptions { DataRoot = "/data", DatabaseDiskPath = "/pg" };
        var disk = new Disk(path => path == "/data" ? ("fs-a", 100, 1000) : ("fs-b", -5, 2000));

        Assert.Equal(new DiskProbe(At, 100, 1000, 0, 2000, false, false), new WorkerDiskProbe(options, disk, () => "6.8.0-generic").Probe(At));
        Assert.True(new WorkerDiskProbe(options, new Disk(_ => ("fs-a", 1, 2)), () => null).Probe(At).Shared);
        Assert.True(new WorkerDiskProbe(options, new Disk(_ => (null, 1, 2)), () => null).Probe(At).Shared); // unknown counts as one
    }

    [Theory]
    [InlineData("6.6.87.2-microsoft-standard-WSL2", true)]
    [InlineData("6.10.14-linuxkit", true)]
    [InlineData("6.8.0-49-generic", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Docker_Desktop_and_WSL_kernels_are_flagged_as_a_virtual_disk(string? release, bool expected)
    {
        Assert.Equal(expected, WorkerDiskProbe.IsVirtualDiskKernel(release));
        Assert.Equal(expected, new WorkerDiskProbe(new WorkerOptions { DataRoot = "/d" }, new Disk(_ => ("x", 1, 2)), () => release).Probe(At).VirtualDisk);
    }

    [Fact]
    public void The_real_probe_reads_this_machine_without_failing()
    {
        var probe = new WorkerDiskProbe(new WorkerOptions { DataRoot = Path.GetTempPath() }, new FileSystemDiskSpace()).Probe(At);

        Assert.True(probe.DataFreeBytes > 0);
        Assert.True(probe.DataTotalBytes >= probe.DataFreeBytes);
    }

    private sealed class Disk(Func<string, (string? Id, long Free, long Total)> of) : IDiskSpace
    {
        public long FreeBytes(string path) => of(path).Free;

        public string? FileSystemId(string path) => of(path).Id;

        public long? TotalBytes(string path) => of(path).Total;
    }
}
