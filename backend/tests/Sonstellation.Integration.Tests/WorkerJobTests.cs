using System.Formats.Tar;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using ICSharpCode.SharpZipLib.BZip2;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using Sonstellation.Application.Ops;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Admin;
using Sonstellation.Domain.Ops;
using Sonstellation.Infrastructure.Admin;
using Sonstellation.Infrastructure.Ingest.Discogs;
using Sonstellation.Infrastructure.Ingest.Jobs;
using Sonstellation.Infrastructure.Ingest.MusicBrainz;
using Sonstellation.Infrastructure.Ingest.Wikimedia;
using Sonstellation.Infrastructure.Ops;

namespace Sonstellation.Integration.Tests;

/// <summary>
/// ADR 0018 §3–4 end to end on Testcontainers with a local HTTP stub for the sources (no real downloads): resolve, free-disk check, range
/// resume, checksum, allow-list, size cap, safe extraction, the existing pipelines as import jobs, a worker stopped mid-download.
/// </summary>
[Trait("Category", "Docker")]
#pragma warning disable CA1001 // The stub is disposed in IAsyncLifetime.DisposeAsync.
public sealed class WorkerJobTests(CatalogDatabase db) : IClassFixture<CatalogDatabase>, IAsyncLifetime
{
    private const string MbVersion = "20261205-002220";
    private const string DiscogsDate = "20261201";
    private static readonly string[] DerivedTables = ["artist_meta", "artist_tag", "release_group_meta", "release_group_tag", "tag"];

    private readonly SourceStub _stub = new();
    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "sonstellation-worker-tests", Guid.NewGuid().ToString("N"));
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 6, 12, 0, 0, TimeSpan.Zero));
    private long _freeBytes = long.MaxValue / 4;
    private long _maxFileBytes = WorkerOptions.Gigabyte;

    private IJobQueue Queue => db.Services.GetRequiredService<IJobQueue>();

    public async Task InitializeAsync()
    {
        await _stub.StartAsync();
        await using (var scope = db.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<OpsDbContext>().Database.MigrateAsync();
            await scope.ServiceProvider.GetRequiredService<Sonstellation.Infrastructure.Admin.AdminDbContext>().Database.MigrateAsync();
        }

        await db.ScalarAsync<int>("WITH d AS (DELETE FROM ops.job RETURNING 1) SELECT count(*)::int FROM d");
        await db.ScalarAsync<int>("WITH d AS (DELETE FROM admin.setting RETURNING 1) SELECT count(*)::int FROM d");
    }

    public async Task DisposeAsync()
    {
        await _stub.DisposeAsync();
        if (Directory.Exists(_dataRoot)) Directory.Delete(_dataRoot, recursive: true);
    }

    [Fact]
    public async Task A_setup_chain_downloads_extracts_and_imports_musicbrainz_and_discogs_and_a_second_run_changes_nothing()
    {
        ServeMusicBrainz();
        ServeDiscogs();
        // Review 4.1, M4: an older release of each source is on the volume, plus a folder that is not a release.
        foreach (var old in new[] { "musicbrainz/20260101-000000", "discogs/20260101", "musicbrainz/fixture" })
        {
            Directory.CreateDirectory(Path.Combine(_dataRoot, old));
            await File.WriteAllTextAsync(Path.Combine(_dataRoot, old, "x"), "x");
        }

        // The import shows the pipeline's stage (ingest.import_run) in its log; polled often so the small fixture import is seen.
        ImportJobRunner.StagePollInterval = TimeSpan.FromMilliseconds(20);
        await RunChainAsync(DataSource.MusicBrainz, DataSource.Discogs);

        var chain = await LastChainAsync();
        Assert.All(chain, j => Assert.Equal(JobState.Succeeded, j.State));
        Assert.Contains(await Queue.GetLogAsync(chain[0].Id, 50, CancellationToken.None),
            l => l.Message.StartsWith($"Extracted {MusicBrainzArchive.Tables.Count} tables", StringComparison.Ordinal));
        // After the import: older releases and the extracted tables are gone; the current archives and other folders stay.
        Assert.False(Directory.Exists(Path.Combine(_dataRoot, "musicbrainz", "20260101-000000")));
        Assert.False(Directory.Exists(Path.Combine(_dataRoot, "discogs", "20260101")));
        Assert.True(Directory.Exists(Path.Combine(_dataRoot, "musicbrainz", "fixture")));
        Assert.False(Directory.Exists(Path.Combine(_dataRoot, "musicbrainz", MbVersion, "extracted")));
        Assert.True(File.Exists(Path.Combine(_dataRoot, "musicbrainz", MbVersion, "mbdump.tar.bz2")));
        Assert.True(File.Exists(Path.Combine(_dataRoot, "discogs", DiscogsDate, $"discogs_{DiscogsDate}_releases.xml.gz")));
        Assert.Contains(await Queue.GetLogAsync(chain[1].Id, 50, CancellationToken.None),
            l => l.Message == "Deleting an older release: musicbrainz/20260101-000000.");
        Assert.Contains(await Queue.GetLogAsync(chain[3].Id, 50, CancellationToken.None),
            l => l.Message == "Deleting an older release: discogs/20260101.");
        Assert.True(await db.ScalarAsync<long>("SELECT count(*) FROM catalog.artist") > 100);
        Assert.True(await db.ScalarAsync<long>("SELECT count(*) FROM catalog.relation WHERE source = 'Discogs'") > 0);
        Assert.Equal("musicbrainz/" + MbVersion + "/extracted", DownloadResult.FromJson(chain[0].Result)!.Path);
        Assert.Equal("done", chain[1].Step);
        Assert.True(chain[1].Rows > 0);
        Assert.Equal("done", chain[4].Step);
        Assert.True(MaintenanceReport.FromJson(chain[4].Result)!.TablesVacuumed > 0);
        var importLog = await Queue.GetLogAsync(chain[1].Id, 50, CancellationToken.None);
        Assert.Contains(importLog, l => l.Message.StartsWith("Import run", StringComparison.Ordinal));
        Assert.Contains(importLog, l => l.Message.StartsWith("Import stage: ", StringComparison.Ordinal));
        Assert.Contains(await Queue.GetLogAsync(chain[1].Id, 50, CancellationToken.None),
            l => l.Message.Contains("Worker__DatabaseDiskPath is not set", StringComparison.Ordinal));
        Assert.Contains(await Queue.GetLogAsync(chain[1].Id, 50, CancellationToken.None),
            l => l.Message == $"Deleting the extracted tables (the archive is kept): musicbrainz/{MbVersion}/extracted.");

        // Kit rule 17 / R-03: a second chain verifies the files already there instead of fetching them, and its imports change nothing.
        var getsBefore = _stub.Requests.Count(r => r.StartsWith("GET", StringComparison.Ordinal) && r.Contains(".tar.bz2", StringComparison.Ordinal));
        await RunChainAsync(DataSource.MusicBrainz, DataSource.Discogs);

        var second = await LastChainAsync();
        Assert.All(second, j => Assert.Equal(JobState.Succeeded, j.State));
        Assert.Equal(0, second[1].Rows);
        Assert.Equal(0, second[3].Rows);
        Assert.Equal(getsBefore, _stub.Requests.Count(r => r.StartsWith("GET", StringComparison.Ordinal) && r.Contains(".tar.bz2", StringComparison.Ordinal)));
        Assert.Contains(await Queue.GetLogAsync(second[0].Id, 50, CancellationToken.None),
            l => l.Message == "mbdump.tar.bz2 is already here and verified (SHA-256).");
    }

    [Fact]
    public async Task A_cut_connection_is_resumed_with_a_range_request_and_the_file_verified()
    {
        var releases = ServeDiscogs(cutAfter: 1000);

        await RunDownloadAsync(DataSource.Discogs);

        var job = (await LastChainAsync())[0];
        Assert.Equal(JobState.Succeeded, job.State);
        Assert.Contains(_stub.Requests, r => r.StartsWith("GET", StringComparison.Ordinal) && r.EndsWith("bytes=1000-", StringComparison.Ordinal));
        var file = Path.Combine(_dataRoot, "discogs", DiscogsDate, $"discogs_{DiscogsDate}_releases.xml.gz");
        Assert.Equal(releases, await File.ReadAllBytesAsync(file));
        Assert.False(File.Exists(file + ".part"));
        Assert.Equal("discogs/" + DiscogsDate + "/" + Path.GetFileName(file), DownloadResult.FromJson(job.Result)!.Path);
        Assert.Equal(releases.Length, job.BytesTotal);
    }

    [Fact]
    public async Task A_worker_stopped_mid_download_releases_the_job_and_the_next_worker_resumes_the_file()
    {
        var stall = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releases = ServeDiscogs(stall: stall);
        await Queue.EnqueueChainAsync([.. JobChain.Plan([DataSource.Discogs]).Select(p => new NewJob(p, "{}"))], "test", CancellationToken.None);
        var part = Path.Combine(_dataRoot, "discogs", DiscogsDate, $"discogs_{DiscogsDate}_releases.xml.gz.part");
        using var stop = new CancellationTokenSource();

        var run = Processor().RunNextAsync("worker-1", stop.Token);
        for (var i = 0; i < 500 && !(File.Exists(part) && new FileInfo(part).Length > 0); i++) await Task.Delay(20);
        await stop.CancelAsync(); // the host stops mid-job
        await run;
        stall.TrySetResult();

        var released = (await LastChainAsync())[0];
        Assert.Equal(JobState.Queued, released.State);
        Assert.Contains("resolve", released.CompletedSteps);
        Assert.True(await Processor().RunNextAsync("worker-2", CancellationToken.None));

        var done = (await LastChainAsync())[0];
        Assert.Equal((JobState.Succeeded, 2), (done.State, done.Attempt));
        Assert.Contains(_stub.Requests, r => r.StartsWith("GET", StringComparison.Ordinal) && r.Contains("bytes=", StringComparison.Ordinal));
        Assert.Equal(releases, await File.ReadAllBytesAsync(part[..^".part".Length]));
        Assert.Contains(await Queue.GetLogAsync(done.Id, 50, CancellationToken.None), l => l.Message.Contains("running → queued", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_checksum_mismatch_fails_the_job_and_deletes_the_file()
    {
        ServeDiscogs(checksum: new string('0', 64));

        await RunDownloadAsync(DataSource.Discogs);

        var chain = await LastChainAsync();
        Assert.Equal((JobState.Failed, JobErrorCodes.ChecksumMismatch), (chain[0].State, chain[0].ErrorCode));
        Assert.Equal(JobState.Cancelled, chain[1].State);
        Assert.Empty(Directory.GetFiles(Path.Combine(_dataRoot, "discogs", DiscogsDate)));
    }

    [Fact]
    public async Task A_missing_checksum_fails_the_job()
    {
        ServeDiscogs();
        _stub.Text(DiscogsKey("download", $"data/2026/discogs_{DiscogsDate}_CHECKSUM.txt"), new string('a', 64) + " other.xml.gz\n");

        await RunDownloadAsync(DataSource.Discogs);

        Assert.Equal(JobErrorCodes.ChecksumMissing, (await LastChainAsync())[0].ErrorCode);
    }

    [Fact]
    public async Task A_redirect_off_the_allow_list_is_refused_and_one_on_it_is_followed()
    {
        ServeMusicBrainz();
        _stub.Redirect("/mb/LATEST", "https://evil.example/LATEST");

        await RunDownloadAsync(DataSource.MusicBrainz);

        Assert.Equal(JobErrorCodes.HostNotAllowed, (await LastChainAsync())[0].ErrorCode);
        Assert.DoesNotContain(_stub.Requests, r => r.Contains(".tar.bz2", StringComparison.Ordinal));

        await db.ScalarAsync<int>("WITH d AS (DELETE FROM ops.job RETURNING 1) SELECT count(*)::int FROM d");
        _stub.Redirect("/mb/LATEST", "/mb/LATEST-moved");
        _stub.Text("/mb/LATEST-moved", MbVersion + "\n");
        await RunDownloadAsync(DataSource.MusicBrainz);
        Assert.Equal(JobState.Succeeded, (await LastChainAsync())[0].State);
    }

    [Fact]
    public async Task A_file_over_the_size_cap_is_refused_before_download()
    {
        ServeDiscogs();
        _maxFileBytes = 100;

        await RunDownloadAsync(DataSource.Discogs);

        Assert.Equal(JobErrorCodes.FileTooLarge, (await LastChainAsync())[0].ErrorCode);
        Assert.DoesNotContain(_stub.Requests, r => r.StartsWith("GET", StringComparison.Ordinal) && r.Contains("releases.xml.gz", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Too_little_free_disk_refuses_the_download_before_a_byte_is_written()
    {
        var releases = ServeDiscogs();
        _freeBytes = releases.Length * 3; // one disk for data and database: the archive plus 2.5 × for the import = 3.5 ×

        await RunDownloadAsync(DataSource.Discogs);

        var job = (await LastChainAsync())[0];
        Assert.Equal(JobErrorCodes.DiskSpace, job.ErrorCode);
        Assert.Contains(await Queue.GetLogAsync(job.Id, 20, CancellationToken.None), l => l.Message.Contains("disk-check-v2", StringComparison.Ordinal));
        Assert.DoesNotContain(_stub.Requests, r => r.StartsWith("GET", StringComparison.Ordinal) && r.Contains("releases.xml.gz", StringComparison.Ordinal));
    }

    [Fact]
    public async Task An_import_is_refused_when_the_database_disk_is_short()
    {
        var input = Path.Combine(_dataRoot, "musicbrainz", "fixture");
        CopyDirectory(FixturePath.MusicBrainz, input);
        _freeBytes = 1;
        await Queue.EnqueueChainAsync([new NewJob(new JobPlan(0, JobKind.Import, DataSource.MusicBrainz), new JobPayload("musicbrainz/fixture").ToJson())],
            "test", CancellationToken.None);

        await Processor(databaseDisk: _dataRoot).RunNextAsync("w", CancellationToken.None);

        Assert.Equal(JobErrorCodes.DiskSpace, (await LastChainAsync())[0].ErrorCode);
    }

    [Fact]
    public async Task An_import_path_outside_the_data_folder_or_missing_is_refused()
    {
        await Queue.EnqueueChainAsync([new NewJob(new JobPlan(0, JobKind.Import, DataSource.Discogs), new JobPayload("../../etc").ToJson())],
            "test", CancellationToken.None);
        await Processor().RunNextAsync("w", CancellationToken.None);
        Assert.Equal(JobErrorCodes.ConfigurationMissing, (await LastChainAsync())[0].ErrorCode);

        await db.ScalarAsync<int>("WITH d AS (DELETE FROM ops.job RETURNING 1) SELECT count(*)::int FROM d");
        await Queue.EnqueueChainAsync([new NewJob(new JobPlan(0, JobKind.Import, DataSource.Discogs), new JobPayload("discogs/none.xml.gz").ToJson())],
            "test", CancellationToken.None);
        await Processor().RunNextAsync("w", CancellationToken.None);
        Assert.Equal(JobErrorCodes.ConfigurationMissing, (await LastChainAsync())[0].ErrorCode);

        await db.ScalarAsync<int>("WITH d AS (DELETE FROM ops.job RETURNING 1) SELECT count(*)::int FROM d");
        await Queue.EnqueueChainAsync([new NewJob(new JobPlan(0, JobKind.Import, DataSource.Discogs), "{}")], "test", CancellationToken.None);
        await Processor().RunNextAsync("w", CancellationToken.None);
        Assert.Equal(JobErrorCodes.ConfigurationMissing, (await LastChainAsync())[0].ErrorCode);
    }

    // Review 4.3, M1 (rule large-delete-override-v2): the refused import records its release; a lift is honoured for that release only.
    [Fact]
    public async Task A_guard_lift_is_honoured_only_for_the_release_that_was_refused()
    {
        const string Shrunk = "20261212-002220";
        ServeMusicBrainz();
        await RunChainAsync(DataSource.MusicBrainz);
        Assert.All(await LastChainAsync(), j => Assert.Equal(JobState.Succeeded, j.State));
        try
        {
            ServeMusicBrainz(version: Shrunk, halvedTable: "l_artist_artist");
            await RunChainAsync(DataSource.MusicBrainz);
            var refused = (await LastChainAsync())[1];
            Assert.Equal((JobState.Failed, JobErrorCodes.DeleteGuard), (refused.State, refused.ErrorCode));
            Assert.Equal(Shrunk, ImportRefusal.FromJson(refused.Result)!.RefusedVersion);

            // A lift given for another release (the administrator saw that one refused, not this one): the guard still applies.
            await RunChainAsync(new JobPayload(AllowLargeDelete: true, ForVersion: MbVersion), DataSource.MusicBrainz);
            var other = (await LastChainAsync())[1];
            Assert.Equal((JobState.Failed, JobErrorCodes.DeleteGuard), (other.State, other.ErrorCode));
            Assert.Contains(await Queue.GetLogAsync(other.Id, 50, CancellationToken.None), l => l.Level == JobLogLevel.Warning
                && l.Message == $"The permission to delete more than delete-guard-v1 permits was given for release {MbVersion}; this import is of {Shrunk}, so the guard applies.");

            // A lift without a release is never honoured.
            await RunChainAsync(new JobPayload(AllowLargeDelete: true), DataSource.MusicBrainz);
            Assert.Equal(JobErrorCodes.DeleteGuard, (await LastChainAsync())[1].ErrorCode);

            await RunChainAsync(new JobPayload(AllowLargeDelete: true, ForVersion: Shrunk), DataSource.MusicBrainz);
            var allowed = (await LastChainAsync())[1];
            Assert.Equal(JobState.Succeeded, allowed.State);
            Assert.Contains(await Queue.GetLogAsync(allowed.Id, 50, CancellationToken.None), l => l.Level == JobLogLevel.Warning
                && l.Message == $"An administrator allowed this import of release {Shrunk} to delete more than delete-guard-v1 permits.");
        }
        finally
        {
            ServeMusicBrainz();
            await RunChainAsync(DataSource.MusicBrainz); // the full fixture again for the other tests
        }
    }

    [Fact]
    public async Task A_pipeline_failure_ends_the_import_with_import_failed()
    {
        var input = Path.Combine(_dataRoot, "musicbrainz", "broken");
        Directory.CreateDirectory(Path.Combine(input, "mbdump"));
        await Queue.EnqueueChainAsync([new NewJob(new JobPlan(0, JobKind.Import, DataSource.MusicBrainz), new JobPayload("musicbrainz/broken").ToJson())],
            "test", CancellationToken.None);

        await Processor().RunNextAsync("w", CancellationToken.None);

        var job = (await LastChainAsync())[0];
        Assert.Equal(JobErrorCodes.ImportFailed, job.ErrorCode);
        Assert.DoesNotContain(await Queue.GetLogAsync(job.Id, 20, CancellationToken.None), l => l.Message.Contains(_dataRoot, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Wikimedia_without_a_user_agent_fails_with_configuration_missing()
    {
        await RunDownloadAsync(DataSource.Wikimedia);

        Assert.Equal(JobErrorCodes.ConfigurationMissing, (await LastChainAsync())[0].ErrorCode);
        Assert.Empty(_stub.Requests);
    }

    [Fact]
    public async Task The_wikimedia_contact_from_the_settings_wins_over_the_environment()
    {
        var options = new WorkerOptions { DataRoot = _dataRoot, WikimediaUserAgent = "Sonstellation/0.1 (https://example.org/env)" };
        var source = new WikimediaUserAgentSource(db.Services.GetRequiredService<IServiceScopeFactory>(), options);
        Assert.Equal("Sonstellation/0.1 (https://example.org/env)", await source.GetAsync(CancellationToken.None));

        await using (var scope = db.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<IAdminStore>().SaveSettingsAsync(
                AdminSettings.Defaults with { WikimediaContact = "maintainer@example.org" }, 0, SetupService.Actor, _time.GetUtcNow(), [], CancellationToken.None);
        }

        Assert.Equal(WikimediaContact.UserAgent("maintainer@example.org"), await source.GetAsync(CancellationToken.None));
        Assert.Equal(WikimediaContact.UserAgent("maintainer@example.org"),
            await new WikimediaUserAgentSource(db.Services.GetRequiredService<IServiceScopeFactory>(), options with { WikimediaUserAgent = null })
                .GetAsync(CancellationToken.None));
    }

    [Fact]
    public async Task A_probe_sizes_the_newest_releases_exactly_and_reads_the_free_space_in_the_control_lane()
    {
        ServeMusicBrainz();
        var releases = ServeDiscogs();
        _freeBytes = 123L * WorkerOptions.Gigabyte;
        await Queue.EnqueueControlAsync(new NewJob(new JobPlan(0, JobKind.Probe, null), "{}"), "setup", null, CancellationToken.None);

        Assert.False(await Processor().RunNextAsync("w", JobLane.Data, CancellationToken.None));
        Assert.True(await Processor().RunNextAsync("w", JobLane.Control, CancellationToken.None));

        var job = (await Queue.GetLatestAsync(JobKind.Probe, CancellationToken.None))!;
        Assert.Equal(JobState.Succeeded, job.State);
        var probe = ProbeResult.FromJson(job.Result)!;
        Assert.Equal(MbVersion, probe.Sources[0].Version);
        Assert.True(probe.Sources[0].Bytes > 0);
        Assert.Equal((DiscogsDate, (long?)releases.Length), (probe.Sources[1].Version, probe.Sources[1].Bytes));
        Assert.Equal((DataSource.Wikimedia, (long?)SetupDiskEstimate.WikimediaBytes), (probe.Sources[2].Source, probe.Sources[2].Bytes));
        Assert.Equal(123L * WorkerOptions.Gigabyte, probe.DataFreeBytes);
        Assert.True(probe.SharedDisk);
        Assert.DoesNotContain(_stub.Requests, r => r.StartsWith("GET", StringComparison.Ordinal) && r.Contains(".tar.bz2", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_probe_reports_an_unreachable_source_with_its_code_and_still_succeeds()
    {
        ServeMusicBrainz();
        await Queue.EnqueueControlAsync(new NewJob(new JobPlan(0, JobKind.Probe, null), "{}"), "setup", null, CancellationToken.None);

        await Processor().RunNextAsync("w", JobLane.Control, CancellationToken.None);

        var job = (await Queue.GetLatestAsync(JobKind.Probe, CancellationToken.None))!;
        Assert.Equal(JobState.Succeeded, job.State);
        var discogs = ProbeResult.FromJson(job.Result)!.Sources[1];
        Assert.Equal((DataSource.Discogs, (long?)null, JobErrorCodes.SourceUnavailable), (discogs.Source, discogs.Bytes, discogs.ErrorCode));
        Assert.Contains(await Queue.GetLogAsync(job.Id, 20, CancellationToken.None), l => l.Level == JobLogLevel.Warning);
    }

    [Fact]
    public async Task The_import_stage_query_runs_against_the_real_schema()
    {
        // 4.1 polled catalog.import_run (the table is ingest.import_run); the NpgsqlException was swallowed, so no stage was ever shown.
        await using var command = db.Services.GetRequiredService<NpgsqlDataSource>().CreateCommand(ImportJobRunner.StageQuery);
        command.Parameters.AddWithValue("s", MusicBrainzPipeline.SourceName);

        Assert.Null(await command.ExecuteScalarAsync());
    }

    [Fact]
    public async Task Extraction_writes_only_the_pipeline_tables_and_markers_whatever_the_archive_holds()
    {
        var archive = Path.Combine(_dataRoot, "evil.tar.bz2");
        Directory.CreateDirectory(_dataRoot);
        await File.WriteAllBytesAsync(archive, TarBz2(
        [
            ("TIMESTAMP", Encoding.UTF8.GetBytes("2026-12-05"), TarEntryType.RegularFile, null),
            ("../escaped", [1], TarEntryType.RegularFile, null),
            ("mbdump/../../escaped2", [1], TarEntryType.RegularFile, null),
            ("/absolute", [1], TarEntryType.RegularFile, null),
            ("mbdump/artist", null, TarEntryType.SymbolicLink, "/etc/passwd"),
            ("mbdump/area", null, TarEntryType.HardLink, "TIMESTAMP"),
            ("mbdump/annotation", [1], TarEntryType.RegularFile, null),
            ("mbdump/gender", Encoding.UTF8.GetBytes("1\tMale\n"), TarEntryType.RegularFile, null),
            ("mbdump", null, TarEntryType.Directory, null),
        ]));
        var target = Path.Combine(_dataRoot, "out");

        var written = await MusicBrainzArchive.ExtractAsync(archive, target, 1 << 20, 1 << 20, _ => Task.CompletedTask, CancellationToken.None);

        var files = Directory.GetFiles(_dataRoot, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(_dataRoot, f).Replace('\\', '/')).Order(StringComparer.Ordinal);
        Assert.Equal(["evil.tar.bz2", "out/TIMESTAMP", "out/mbdump/gender"], files);
        Assert.Equal(17, written);
        Assert.Null(MusicBrainzArchive.RelativePath("mbdump/./artist"));
        Assert.Null(MusicBrainzArchive.RelativePath("./TIMESTAMP"));
        Assert.Contains("artist", MusicBrainzArchive.Tables);
        Assert.Equal(29, MusicBrainzArchive.Tables.Count);
    }

    [Fact]
    public async Task Extraction_reports_progress_inside_one_large_member_extracted_or_skipped()
    {
        // Found by the clean-install rehearsal (slice 4.6): progress was reported only between members, so the bar stood still for minutes
        // inside the multi-gigabyte tables of the full dump, which reads as a hanging worker.
        Directory.CreateDirectory(_dataRoot);
        var noise = new byte[6 << 20];
        new Random(46).NextBytes(noise);
        foreach (var member in new[] { "mbdump/recording", "mbdump/gender" })
        {
            var archive = Path.Combine(_dataRoot, member.Replace('/', '-') + ".tar.bz2");
            await File.WriteAllBytesAsync(archive, TarBz2([(member, noise, TarEntryType.RegularFile, null)]));
            var length = new FileInfo(archive).Length;
            var reports = new List<long>();

            await MusicBrainzArchive.ExtractAsync(archive, Path.Combine(_dataRoot, "out-" + Path.GetFileName(archive)), 16 << 20, 16 << 20,
                bytes => { lock (reports) reports.Add(bytes); return Task.CompletedTask; }, CancellationToken.None, reportEvery: TimeSpan.FromMilliseconds(5));

            Assert.Equal(length, reports[^1]);
            Assert.Equal(reports.Order(), reports);
            Assert.True(reports.Count(bytes => bytes > 0 && bytes < length) >= 2, $"{member}: {reports.Count} reports, none inside the member");
        }
    }

    [Fact]
    public async Task Extraction_refuses_an_oversized_member_and_a_broken_archive()
    {
        Directory.CreateDirectory(_dataRoot);
        var archive = Path.Combine(_dataRoot, "big.tar.bz2");
        await File.WriteAllBytesAsync(archive, TarBz2([("mbdump/gender", new byte[100], TarEntryType.RegularFile, null)]));
        var broken = Path.Combine(_dataRoot, "broken.tar.bz2");
        await File.WriteAllBytesAsync(broken, Encoding.UTF8.GetBytes("BZh9 not really"));

        var big = await Assert.ThrowsAsync<JobFailedException>(() =>
            MusicBrainzArchive.ExtractAsync(archive, Path.Combine(_dataRoot, "a"), 99, 1000, _ => Task.CompletedTask, CancellationToken.None));
        var total = await Assert.ThrowsAsync<JobFailedException>(() =>
            MusicBrainzArchive.ExtractAsync(archive, Path.Combine(_dataRoot, "b"), 1000, 99, _ => Task.CompletedTask, CancellationToken.None));
        var bad = await Assert.ThrowsAsync<JobFailedException>(() =>
            MusicBrainzArchive.ExtractAsync(broken, Path.Combine(_dataRoot, "c"), 1000, 1000, _ => Task.CompletedTask, CancellationToken.None));

        Assert.All(new[] { big, total, bad }, e => Assert.Equal(JobErrorCodes.ArchiveInvalid, e.ErrorCode));
    }

    [Fact]
    public async Task A_stored_release_with_an_unsafe_name_is_refused_on_resume()
    {
        await Queue.EnqueueChainAsync([.. JobChain.Plan([DataSource.Discogs]).Select(p => new NewJob(p, "{}"))], "test", CancellationToken.None);
        var unsafeRelease = new DownloadResult("../../escape", [new DumpFile("x.xml.gz", new Uri(_stub.BaseUri, "x"), new string('a', 64), 10)]);
        await db.ScalarAsync<int>(
            $"WITH u AS (UPDATE ops.job SET result = '{unsafeRelease.ToJson()}'::jsonb, completed_steps = ARRAY['resolve'] WHERE chain_order = 0 RETURNING 1) SELECT count(*)::int FROM u");

        await Processor().RunNextAsync("w", CancellationToken.None);

        Assert.Equal(JobErrorCodes.SourceUnavailable, (await LastChainAsync())[0].ErrorCode);
        Assert.False(Directory.Exists(Path.GetFullPath(Path.Combine(_dataRoot, "..", "escape"))));
    }

    [Fact]
    public void The_allow_list_takes_https_to_listed_hosts_only()
    {
        var downloader = new SourceDownloader(new HttpClient(), new WorkerOptions { DataRoot = _dataRoot });

        Assert.True(downloader.IsAllowed(new Uri("https://data.metabrainz.org/pub/musicbrainz/data/fullexport/LATEST")));
        Assert.True(downloader.IsAllowed(new Uri("https://DATA.DISCOGS.COM/?download=x")));
        Assert.False(downloader.IsAllowed(new Uri("http://data.metabrainz.org/LATEST")));
        Assert.False(downloader.IsAllowed(new Uri("https://data.metabrainz.org.evil.example/LATEST")));
        Assert.False(downloader.IsAllowed(new Uri("https://user:pw@data.discogs.com/")));
        Assert.False(downloader.IsAllowed(new Uri("http://127.0.0.1/")));
        Assert.False(downloader.IsAllowed(new Uri("ftp://data.discogs.com/")));
        Assert.True(downloader.IsAllowed(new Uri("https://data.discogs.com:443/x")));
        Assert.False(downloader.IsAllowed(new Uri("https://data.discogs.com:8443/x"))); // review 4.1, L4: the default port only
        Assert.False(downloader.IsAllowed(new Uri("https://data.metabrainz.org:22/LATEST")));
    }

    [Fact]
    public void Data_paths_stay_inside_the_data_folder()
    {
        Assert.Equal(Path.GetFullPath(Path.Combine(_dataRoot, "a", "b")), DataPaths.Resolve(_dataRoot, "a/b"));
        foreach (var bad in new[] { "..", "../x", "a/../../x", Path.GetFullPath("/tmp") })
        {
            Assert.Equal(JobErrorCodes.ConfigurationMissing, Assert.Throws<JobFailedException>(() => DataPaths.Resolve(_dataRoot, bad)).ErrorCode);
        }

        Assert.Equal(0, DataPaths.SizeOf(Path.Combine(_dataRoot, "missing")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_resumed_download_verifies_its_finished_file_again_and_refuses_one_that_changed(bool changed)
    {
        var releases = ServeDiscogs();
        var name = $"discogs_{DiscogsDate}_releases.xml.gz";
        await Queue.EnqueueChainAsync([.. JobChain.Plan([DataSource.Discogs]).Select(p => new NewJob(p, "{}"))], "test", CancellationToken.None);
        var release = new DownloadResult(DiscogsDate, [new DumpFile(name, new Uri(_stub.BaseUri, "files/" + name), Sha(releases), releases.Length)]);
        await db.ScalarAsync<int>($"""
            WITH u AS (UPDATE ops.job SET result = '{release.ToJson()}'::jsonb, completed_steps = ARRAY['resolve', 'fetch:{name}']
                       WHERE chain_order = 0 RETURNING 1) SELECT count(*)::int FROM u
            """);
        var target = Path.Combine(_dataRoot, "discogs", DiscogsDate, name);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        var onDisk = releases.ToArray();
        if (changed) onDisk[^1] ^= 0xFF; // same length, other content: replaced while no worker held the job
        await File.WriteAllBytesAsync(target, onDisk);

        await Processor().RunNextAsync("w", CancellationToken.None);

        var job = (await LastChainAsync())[0];
        Assert.DoesNotContain(_stub.Requests, r => r.StartsWith("GET", StringComparison.Ordinal) && r.Contains(name, StringComparison.Ordinal));
        if (changed)
        {
            Assert.Equal((JobState.Failed, JobErrorCodes.ChecksumMismatch), (job.State, job.ErrorCode));
            Assert.False(File.Exists(target));
        }
        else
        {
            Assert.Equal(JobState.Succeeded, job.State);
            Assert.Contains(await Queue.GetLogAsync(job.Id, 50, CancellationToken.None), l => l.Message == $"{name} verified again (SHA-256) before it is used.");
        }
    }

    [Fact]
    public async Task A_download_cancelled_by_an_administrator_deletes_its_partial_files()
    {
        var stall = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        ServeDiscogs(stall: stall);
        await Queue.EnqueueChainAsync([.. JobChain.Plan([DataSource.Discogs]).Select(p => new NewJob(p, "{}"))], "test", CancellationToken.None);
        var part = Path.Combine(_dataRoot, "discogs", DiscogsDate, $"discogs_{DiscogsDate}_releases.xml.gz.part");

        var run = Processor(heartbeat: TimeSpan.FromMilliseconds(100)).RunNextAsync("w", CancellationToken.None);
        for (var i = 0; i < 500 && !(File.Exists(part) && new FileInfo(part).Length > 0); i++) await Task.Delay(20);
        var job = (await LastChainAsync())[0];
        var audit = AuditEntry.JobCancelRequested(Guid.NewGuid(), DateTimeOffset.UtcNow, new Actor("admin-subject", "admin"), job.Id);
        Assert.Equal(CancelRequest.Requested, await Queue.RequestCancelAsync(job.Id, audit, CancellationToken.None));
        await run.WaitAsync(TimeSpan.FromSeconds(30));
        stall.TrySetResult();

        var cancelled = (await LastChainAsync())[0];
        Assert.Equal((JobState.Cancelled, JobErrorCodes.CancelledByAdmin), (cancelled.State, cancelled.ErrorCode));
        Assert.False(File.Exists(part));
        Assert.False(File.Exists(part + ".etag"));
        Assert.Contains(await Queue.GetLogAsync(job.Id, 50, CancellationToken.None),
            l => l.Message.StartsWith("Deleting a partial file of this download: discogs/", StringComparison.Ordinal));
    }

    [Fact]
    public async Task At_worker_start_partial_files_no_unfinished_chain_resumes_are_removed()
    {
        await Queue.EnqueueChainAsync([.. JobChain.Plan([DataSource.Discogs]).Select(p => new NewJob(p, "{}"))], "test", CancellationToken.None);
        var release = new DownloadResult(DiscogsDate, [new DumpFile("a.xml.gz", new Uri(_stub.BaseUri, "a"), new string('a', 64), 10)]);
        await db.ScalarAsync<int>(
            $"WITH u AS (UPDATE ops.job SET result = '{release.ToJson()}'::jsonb WHERE chain_order = 0 RETURNING 1) SELECT count(*)::int FROM u");
        // C-L1: the setup screen's probes (control lane) since the download began must not push its chain out of sight — the partial file
        // of a download that will resume was deleted as an orphan once more than twenty probes had run.
        for (var i = 0; i < 25; i++)
        {
            await Queue.EnqueueControlAsync(new NewJob(new JobPlan(0, JobKind.Probe, null), "{}"), "setup", null, CancellationToken.None);
            await using var probe = await Queue.ClaimInLaneAsync("w", TimeSpan.FromMinutes(1), JobLane.Control, CancellationToken.None);
            await probe!.CompleteAsync(JobOutcome.Succeeded, CancellationToken.None);
        }

        string[] owned = [$"discogs/{DiscogsDate}/a.xml.gz.part"];
        string[] orphans = ["discogs/20261101/b.xml.gz.part", "discogs/20261101/b.xml.gz.part.etag", "musicbrainz/20261101-000000/extracted.part/x"];
        string[] kept = ["musicbrainz/20261101-000000/mbdump.tar.bz2", "musicbrainz/fixture/y.part"];
        foreach (var file in owned.Concat(orphans).Concat(kept))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(_dataRoot, file))!);
            await File.WriteAllTextAsync(Path.Combine(_dataRoot, file), "x");
        }

        var removed = await Cleanup().RemoveOrphanPartsAsync(CancellationToken.None);

        Assert.Equal(3, removed);
        Assert.All(orphans, f => Assert.False(File.Exists(Path.Combine(_dataRoot, f))));
        Assert.All(owned.Concat(kept), f => Assert.True(File.Exists(Path.Combine(_dataRoot, f))));
    }

    [Fact]
    public async Task The_disk_check_counts_download_and_database_growth_together_only_on_one_file_system()
    {
        var releases = ServeDiscogs();
        var databaseDisk = Path.Combine(_dataRoot, "pgdata");
        long free = releases.Length * 3; // each disk alone holds its share (1 × and 2.5 ×), together they do not (3.5 ×)
        var shared = new FakeDisk(() => free, fileSystemOf: _ => "254:1");
        var separate = new FakeDisk(() => free, fileSystemOf: p => p.StartsWith(databaseDisk, StringComparison.Ordinal) ? "254:2" : "254:1");

        await Queue.EnqueueChainAsync([.. JobChain.Plan([DataSource.Discogs]).Select(p => new NewJob(p, "{}"))], "test", CancellationToken.None);
        await Processor(databaseDisk, shared).RunNextAsync("w", CancellationToken.None);
        var refused = (await LastChainAsync())[0];
        var refusedLog = await Queue.GetLogAsync(refused.Id, 20, CancellationToken.None);
        await db.ScalarAsync<int>("WITH d AS (DELETE FROM ops.job RETURNING 1) SELECT count(*)::int FROM d");
        await Queue.EnqueueChainAsync([.. JobChain.Plan([DataSource.Discogs]).Select(p => new NewJob(p, "{}"))], "test", CancellationToken.None);
        await Processor(databaseDisk, separate).RunNextAsync("w", CancellationToken.None);

        Assert.Equal(JobErrorCodes.DiskSpace, refused.ErrorCode);
        Assert.Contains(refusedLog, l => l.Message.Contains("on the disk the data folder and the database share (disk-check-v2)", StringComparison.Ordinal));
        Assert.Equal(JobState.Succeeded, (await LastChainAsync())[0].State);
    }

    [Fact]
    public void The_mount_table_names_the_device_of_the_longest_mount_point_holding_a_path()
    {
        const string MountInfo = """
            22 1 0:21 / / rw,relatime - overlay overlay rw
            30 22 254:1 /docker/volumes/data/_data /data rw,relatime - ext4 /dev/vda1 rw
            31 22 254:1 /docker/volumes/pgdata/_data /pgdata ro,relatime - ext4 /dev/vda1 rw
            32 30 0:50 /host /data/host\040mount rw - fakeowner grpcfuse rw
            bad line
            """;

        Assert.Equal("254:1", MountTable.DeviceOf(MountInfo, "/data/musicbrainz/x"));
        Assert.Equal("254:1", MountTable.DeviceOf(MountInfo, "/pgdata"));
        Assert.Equal("0:50", MountTable.DeviceOf(MountInfo, "/data/host mount/x"));
        Assert.Equal("0:21", MountTable.DeviceOf(MountInfo, "/datax"));
        Assert.Null(MountTable.DeviceOf("", "/data"));
        Assert.True(DataPaths.SameFileSystem(new FakeDisk(() => 0, fileSystemOf: p => p == "/a" ? "1:1" : null), "/a", "/b")); // unknown = shared
        Assert.False(DataPaths.SameFileSystem(new FakeDisk(() => 0, fileSystemOf: p => p == "/a" ? "1:1" : "1:2"), "/a", "/b"));
    }

    [Fact]
    public async Task An_empty_core_table_in_the_archives_fails_the_download_before_any_import()
    {
        ServeMusicBrainz(emptyTable: "artist");

        await RunDownloadAsync(DataSource.MusicBrainz);

        var chain = await LastChainAsync();
        Assert.Equal((JobState.Failed, JobErrorCodes.ArchiveInvalid), (chain[0].State, chain[0].ErrorCode));
        Assert.Equal(JobState.Cancelled, chain[1].State);
        Assert.Contains(await Queue.GetLogAsync(chain[0].Id, 20, CancellationToken.None),
            l => l.Message == "The MusicBrainz archives hold empty core tables: artist.");
    }

    [Fact]
    public async Task A_truncated_member_is_refused()
    {
        Directory.CreateDirectory(_dataRoot);
        var tar = Tar([("mbdump/gender", new byte[2000], TarEntryType.RegularFile, null)]);
        var archive = Path.Combine(_dataRoot, "cut.tar.bz2");
        await File.WriteAllBytesAsync(archive, Bz2(tar.AsSpan(0, 512 + 1000).ToArray())); // the header, then half of the data

        var refused = await Assert.ThrowsAsync<JobFailedException>(() =>
            MusicBrainzArchive.ExtractAsync(archive, Path.Combine(_dataRoot, "out"), 1 << 20, 1 << 20, _ => Task.CompletedTask, CancellationToken.None));

        // TarReader itself throws at the cut in this runtime; the length check after the copy is the guard for a reader that would not.
        Assert.Equal(JobErrorCodes.ArchiveInvalid, refused.ErrorCode);
        Assert.True(refused.Message is "mbdump/gender is shorter than its header says." or "cut.tar.bz2 is not a readable tar.bz2 archive.", refused.Message);
    }

    [Fact]
    public void Job_payload_secrets_need_a_protected_key_ring_outside_development()
    {
        var provider = new Microsoft.AspNetCore.DataProtection.EphemeralDataProtectionProvider();
        var unprotected = new DataProtectionJobPayloadProtector(provider, new(Protected: false, UnprotectedAllowed: false));
        var development = new DataProtectionJobPayloadProtector(provider, new(Protected: false, UnprotectedAllowed: true));
        var protectedRing = new DataProtectionJobPayloadProtector(provider, new(Protected: true, UnprotectedAllowed: false));

        var sealedText = development.Protect("p", "secret");

        Assert.Throws<InvalidOperationException>(() => unprotected.Protect("p", "secret"));
        Assert.Throws<InvalidOperationException>(() => unprotected.Unprotect("p", sealedText)); // review 4.1, L9: no decrypting either
        Assert.Equal("secret", protectedRing.Unprotect("p", sealedText));
        // The worker's host refuses to start outside Development without the certificate (Program: requireProtectedKeyRing).
        var empty = new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build();
        Assert.Throws<InvalidOperationException>(() =>
            new ServiceCollection().AddSonstellationDataProtection(empty, requireProtectedKeyRing: true));
    }

    private Task RunChainAsync(params DataSource[] sources) => RunChainAsync(new JobPayload(), sources);

    private async Task RunChainAsync(JobPayload importPayload, params DataSource[] sources)
    {
        await Queue.EnqueueChainAsync([.. JobChain.Plan(sources).Select(p => new NewJob(p, p.Kind == JobKind.Import ? importPayload.ToJson() : "{}"))],
            "test", CancellationToken.None);
        var processor = Processor();
        for (var i = 0; i < 20 && await processor.RunNextAsync("w", CancellationToken.None); i++)
        {
        }
    }

    private async Task RunDownloadAsync(DataSource source)
    {
        await Queue.EnqueueChainAsync([.. JobChain.Plan([source]).Select(p => new NewJob(p, "{}"))], "test", CancellationToken.None);
        await Processor().RunNextAsync("w", CancellationToken.None);
    }

    private async Task<IReadOnlyList<JobRecord>> LastChainAsync() => await Queue.ListRecentAsync(1, CancellationToken.None);

    private JobProcessor Processor(string? databaseDisk = null, IDiskSpace? diskSpace = null, TimeSpan? heartbeat = null)
    {
        var options = new WorkerOptions
        {
            DataRoot = _dataRoot,
            AllowedHosts = ["127.0.0.1"],
            AllowLoopbackHttp = true,
            MusicBrainzBaseUri = new Uri(_stub.BaseUri, "mb/"),
            DiscogsBaseUri = new Uri(_stub.BaseUri, "discogs/"),
            MaxFileBytes = _maxFileBytes,
            DatabaseDiskPath = databaseDisk,
        };
        var downloader = new SourceDownloader(new HttpClient(SourceDownloader.CreateHandler()), options);
        var disk = diskSpace ?? new FakeDisk(() => _freeBytes);
        var data = db.Services.GetRequiredService<NpgsqlDataSource>();
        IJobRunner[] runners =
        [
            new DownloadJobRunner(downloader, new DumpSources(downloader, options, _time), options, disk, data, _time, NullLoggerFactory.Instance,
                new WikimediaUserAgentSource(db.Services.GetRequiredService<IServiceScopeFactory>(), options)),
            new ImportJobRunner(Queue, options, disk, data, db.Services.GetRequiredService<MusicBrainzPipeline>(),
                db.Services.GetRequiredService<WikimediaPipeline>(), db.Services.GetRequiredService<DiscogsPipeline>(), NullLogger<ImportJobRunner>.Instance),
            new MaintenanceJobRunner(new PostgresDatabaseMaintenance(data, options, disk)),
            new ProbeJobRunner(new DumpSources(downloader, options, _time), options, disk, _time),
        ];
        var timing = heartbeat is { } beat ? new JobProcessorOptions(JobProcessorOptions.Default.Lease, beat) : JobProcessorOptions.Default;
        return new JobProcessor(Queue, runners, timing, TimeProvider.System, NullLogger<JobProcessor>.Instance, [Cleanup(options)]);
    }

    private DataFolderCleanup Cleanup(WorkerOptions? options = null) =>
        new(options ?? new WorkerOptions { DataRoot = _dataRoot }, Queue, NullLogger<DataFolderCleanup>.Instance);

    private void ServeMusicBrainz(string? emptyTable = null, string version = MbVersion, string? halvedTable = null)
    {
        var root = FixturePath.MusicBrainz;
        var markers = MusicBrainzArchive.Markers.Where(m => File.Exists(Path.Combine(root, m)))
            .Select(m => (m, (byte[]?)File.ReadAllBytes(Path.Combine(root, m)), TarEntryType.RegularFile, (string?)null)).ToList();
        var tables = Directory.GetFiles(Path.Combine(root, "mbdump")).Select(Path.GetFileName).ToList();
        byte[] Rows(string t)
        {
            if (t == emptyTable) return [];
            var file = Path.Combine(root, "mbdump", t);
            if (t != halvedTable) return File.ReadAllBytes(file);
            var lines = File.ReadAllLines(file);
            return Encoding.UTF8.GetBytes(string.Concat(lines.Take(lines.Length / 2).Select(l => l + "\n")));
        }

        (string, byte[]?, TarEntryType, string?) Table(string? t) => ("mbdump/" + t, Rows(t!), TarEntryType.RegularFile, null);
        var core = TarBz2([.. markers, .. tables.Where(t => !DerivedTables.Contains(t)).Select(Table)]);
        var derived = TarBz2([.. markers, .. tables.Where(t => DerivedTables.Contains(t)).Select(Table)]);
        _stub.Text("/mb/LATEST", version + "\n");
        _stub.Text($"/mb/{version}/SHA256SUMS",
            $"{new string('1', 64)} *mbdump-edit.tar.bz2\n{Sha(core)} *mbdump.tar.bz2\n{Sha(derived)} *mbdump-derived.tar.bz2\n");
        _stub.File($"/mb/{version}/mbdump.tar.bz2", core);
        _stub.File($"/mb/{version}/mbdump-derived.tar.bz2", derived);
    }

    private byte[] ServeDiscogs(int? cutAfter = null, TaskCompletionSource? stall = null, string? checksum = null)
    {
        using var buffer = new MemoryStream();
        using (var gzip = new GZipStream(buffer, CompressionLevel.Fastest, leaveOpen: true))
        using (var xml = File.OpenRead(FixturePath.Discogs)) xml.CopyTo(gzip);
        var releases = buffer.ToArray();
        var name = $"discogs_{DiscogsDate}_releases.xml.gz";
        // November has both files; December too; a January dump still being uploaded has no checksum yet and is skipped (slice 4.3).
        _stub.Text(DiscogsKey("prefix", "data/2026/"),
            $"""<a href="?download=data%2F2026%2Fdiscogs_20261101_releases.xml.gz">old</a><a href="?download=data%2F2026%2Fdiscogs_20261101_CHECKSUM.txt">old sums</a><a href="?download=data%2F2026%2F{name}">new</a><a href="?download=data%2F2026%2Fdiscogs_{DiscogsDate}_CHECKSUM.txt">sums</a><a href="?download=data%2F2026%2Fdiscogs_20261231_releases.xml.gz">uploading</a>""");
        _stub.Text(DiscogsKey("download", $"data/2026/discogs_{DiscogsDate}_CHECKSUM.txt"),
            $"{new string('2', 64)} discogs_{DiscogsDate}_artists.xml.gz\n{checksum ?? Sha(releases)} {name}\n");
        // The file itself is served through a same-host redirect, as a mirror might.
        _stub.Redirect(DiscogsKey("download", $"data/2026/{name}"), "/files/" + name);
        _stub.File("/files/" + name, releases, cutAfter, stall);
        return releases;
    }

    private static string DiscogsKey(string parameter, string key) => $"/discogs/?{parameter}={Uri.EscapeDataString(key)}";

    private static string Sha(byte[] data) => Convert.ToHexStringLower(SHA256.HashData(data));

    private static byte[] TarBz2(IEnumerable<(string Name, byte[]? Data, TarEntryType Type, string? Link)> entries) => Bz2(Tar(entries));

    private static byte[] Bz2(byte[] data)
    {
        using var output = new MemoryStream();
        using (var bzip2 = new BZip2OutputStream(output) { IsStreamOwner = false }) bzip2.Write(data);
        return output.ToArray();
    }

    private static byte[] Tar(IEnumerable<(string Name, byte[]? Data, TarEntryType Type, string? Link)> entries)
    {
        using var output = new MemoryStream();
        using (var tar = new TarWriter(output, TarEntryFormat.Ustar, leaveOpen: true))
        {
            foreach (var (name, data, type, link) in entries)
            {
                var entry = new PaxTarEntry(type, name);
                if (data is not null) entry.DataStream = new MemoryStream(data);
                if (link is not null) entry.LinkName = link;
                tar.WriteEntry(entry);
            }
        }

        return output.ToArray();
    }

    private static void CopyDirectory(string from, string to)
    {
        foreach (var file in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(to, Path.GetRelativePath(from, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
    }

    private sealed class FakeDisk(Func<long> free, Func<string, long>? freeOf = null, Func<string, string?>? fileSystemOf = null) : IDiskSpace
    {
        public long FreeBytes(string path) => freeOf?.Invoke(path) ?? free();

        public string? FileSystemId(string path) => fileSystemOf is null ? "one-disk" : fileSystemOf(path);
    }
}
#pragma warning restore CA1001
