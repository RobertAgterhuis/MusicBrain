using Sonstellation.Application.Ports;
using Sonstellation.Infrastructure.Ingest;
using Sonstellation.Infrastructure.Ingest.Jobs;

namespace Sonstellation.Integration.Tests;

/// <summary>
/// Clean-install rehearsal (slice 4.6): the Discogs import read its dump for nine minutes under the step "import:stage" without a
/// percentage, and the help tells an administrator to restart a job that makes no progress. An import now reports the bytes it has read of
/// the files it reads, and no total (an honest "busy") in the stages that are one SQL statement.
/// </summary>
public sealed class ImportProgressTests
{
    [Fact]
    public void A_meter_has_no_total_until_a_file_reading_stage_begins_and_none_after_it_ends()
    {
        var readings = new List<ImportReading>();
        var meter = new ImportMeter(readings.Add);

        Assert.Equal(new ImportReading(0, null), meter.Reading);
        meter.Add(10); // outside a stage: nothing to count against
        meter.Begin(100);
        meter.Add(40);
        meter.Add(0);
        meter.Add(-5);
        meter.Add(60);
        Assert.Equal(new ImportReading(100, 100), meter.Reading);
        meter.End();

        Assert.Equal(new ImportReading(0, null), meter.Reading);
        Assert.Equal([new(0, 100), new(40, 100), new(100, 100), new(0, null)], readings);
    }

    [Fact]
    public void A_meter_never_reads_more_than_its_total_and_a_second_stage_starts_at_zero()
    {
        var meter = new ImportMeter();

        meter.Begin(100);
        meter.Add(150); // the file grew while it was read
        Assert.Equal(new ImportReading(100, 100), meter.Reading);
        meter.Begin(-1);
        Assert.Equal(new ImportReading(0, 0), meter.Reading);
        meter.Begin(20);
        meter.Add(5);

        Assert.Equal(new ImportReading(5, 20), meter.Reading);
    }

    [Fact]
    public async Task A_meter_can_be_read_while_another_thread_counts()
    {
        var meter = new ImportMeter();
        meter.Begin(4_000_000);
        var seen = new List<long>();

        var counting = Task.Run(() =>
        {
            for (var i = 0; i < 4_000_000; i++) meter.Add(1);
        });
        while (!counting.IsCompleted) seen.Add(meter.Reading.BytesDone);
        await counting;

        Assert.Equal(new ImportReading(4_000_000, 4_000_000), meter.Reading);
        Assert.Equal(seen.Order(), seen);
    }

    [Fact]
    public void The_job_reports_the_stage_with_the_bytes_read_and_only_when_something_changed()
    {
        var reading = new ImportReading(0, 500);

        Assert.Null(ImportJobRunner.NextReport(null, reading, null)); // the pipeline has no stage yet
        var first = ImportJobRunner.NextReport("stage", reading, null);
        Assert.Equal(new JobProgress("import:stage", 0, 500), first);
        Assert.Null(ImportJobRunner.NextReport("stage", reading, first)); // nothing moved: nothing written
        var moved = ImportJobRunner.NextReport("stage", new ImportReading(200, 500), first);
        Assert.Equal(new JobProgress("import:stage", 200, 500), moved);

        // A set-based stage has no total: the screens show "busy" and a step label, never a bar frozen at 100 %.
        var project = ImportJobRunner.NextReport("project", new ImportReading(0, null), moved);
        Assert.Equal(new JobProgress("import:project"), project);
        Assert.Null(ImportJobRunner.NextReport("project", new ImportReading(0, null), project));
    }
}
