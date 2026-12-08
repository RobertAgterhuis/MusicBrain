using System.Formats.Tar;
using System.Text.RegularExpressions;
using ICSharpCode.SharpZipLib.BZip2;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Ops;

namespace Sonstellation.Infrastructure.Ingest.Jobs;

/// <summary>
/// Extracts what the MusicBrainz pipeline reads from a dump archive (<c>tar.bz2</c>, one bzip2 stream): the marker files at the root and
/// <c>mbdump/&lt;table&gt;</c> for the tables of <c>mb_raw.sql</c>. Nothing else is written: a member is extracted only when its name is on
/// that list (so <c>..</c>, absolute paths and links can never reach the disk), only regular files, and within the size caps (ADR 0018,
/// security review of slice 4.1). The archive is streamed; memory stays flat (kit rule 18).
/// </summary>
public static partial class MusicBrainzArchive
{
    public static readonly IReadOnlyList<string> Markers = ["TIMESTAMP", "SCHEMA_SEQUENCE", "REPLICATION_SEQUENCE", "COPYING"];

    private static readonly Lazy<IReadOnlySet<string>> TableNames = new(() =>
        MbRawTable().Matches(EmbeddedSql.Read("Ingest/MusicBrainz/mb_raw.sql")).Select(m => m.Groups["name"].Value).ToHashSet(StringComparer.Ordinal));

    /// <summary>The tables the pipeline stages (from <c>mb_raw.sql</c>, the pipeline's own list).</summary>
    public static IReadOnlySet<string> Tables => TableNames.Value;

    /// <summary>Extracts into <paramref name="targetDirectory"/>; returns the bytes written. <paramref name="progress"/> gets the compressed bytes read, every <paramref name="reportEvery"/> (default one second) — also inside one member, extracted or skipped: the largest tables take minutes each.</summary>
    public static async Task<long> ExtractAsync(
        string archive, string targetDirectory, long maxFileBytes, long maxTotalBytes, Func<long, Task> progress, CancellationToken cancellationToken,
        TimeSpan? reportEvery = null)
    {
        ArgumentNullException.ThrowIfNull(progress);
        Directory.CreateDirectory(Path.Combine(targetDirectory, "mbdump"));
        await using var file = new FileStream(archive, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, useAsync: true);
        var counted = new CountingReadStream(file);
        using var stopReports = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        // A report that fails (the job was lost or cancelled) stops the extraction at once; its exception is the one the caller sees.
        using var work = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var reports = ReportAsync(counted, progress, reportEvery ?? TimeSpan.FromSeconds(1), work, stopReports.Token);
        cancellationToken = work.Token;
        long total = 0;
        try
        {
            await using var bzip2 = new BZip2InputStream(counted) { IsStreamOwner = false };
            await using var tar = new TarReader(bzip2);
            while (await tar.GetNextEntryAsync(copyData: false, cancellationToken).ConfigureAwait(false) is { } entry)
            {
                if (entry.EntryType is not (TarEntryType.RegularFile or TarEntryType.V7RegularFile) || RelativePath(entry.Name) is not { } relative)
                {
                    continue;
                }

                if (entry.Length > maxFileBytes || total + entry.Length > maxTotalBytes)
                {
                    throw new JobFailedException(JobErrorCodes.ArchiveInvalid, $"{Path.GetFileName(archive)}: {relative} is larger than allowed.");
                }

                total += await WriteAsync(entry, Path.Combine(targetDirectory, relative), cancellationToken).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is InvalidDataException or FormatException or EndOfStreamException
                                   or ICSharpCode.SharpZipLib.SharpZipBaseException)
        {
            throw new JobFailedException(JobErrorCodes.ArchiveInvalid, $"{Path.GetFileName(archive)} is not a readable tar.bz2 archive.");
        }
        finally
        {
            // The reporter ends before anything else reports for this job: one report at a time, in order.
            await stopReports.CancelAsync().ConfigureAwait(false);
            await reports.ConfigureAwait(false);
        }

        await progress(file.Length).ConfigureAwait(false);
        return total;
    }

    /// <summary>Reports the position on a clock of its own until <paramref name="cancellationToken"/> ends it; a report that fails cancels <paramref name="work"/> and is rethrown to whoever awaits this task.</summary>
    private static async Task ReportAsync(
        CountingReadStream source, Func<long, Task> progress, TimeSpan every, CancellationTokenSource work, CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(every);
        while (true)
        {
            try
            {
                if (!await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false)) return;
            }
            catch (OperationCanceledException)
            {
                return;
            }

            try
            {
                await progress(source.BytesRead).ConfigureAwait(false);
            }
            catch
            {
                await work.CancelAsync().ConfigureAwait(false);
                throw;
            }
        }
    }

    /// <summary>Counts what is read from the archive file so another thread can ask how far extraction is; the file stream's own position is not safe to read concurrently.</summary>
    private sealed class CountingReadStream(Stream inner) : Stream
    {
        private long _bytesRead;

        public long BytesRead => Volatile.Read(ref _bytesRead);

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => inner.Length;

        public override long Position { get => BytesRead; set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count) => Count(inner.Read(buffer, offset, count));

        public override int Read(Span<byte> buffer) => Count(inner.Read(buffer));

        public override int ReadByte()
        {
            var value = inner.ReadByte();
            if (value >= 0) Count(1);
            return value;
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        private int Count(int read)
        {
            if (read > 0) Volatile.Write(ref _bytesRead, _bytesRead + read);
            return read;
        }
    }

    /// <summary>The path to write a member to, or null when the pipeline does not read it. Exact names only; no normalisation is applied.</summary>
    public static string? RelativePath(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (Markers.Contains(name)) return name;
        const string Prefix = "mbdump/";
        return name.StartsWith(Prefix, StringComparison.Ordinal) && Tables.Contains(name[Prefix.Length..]) ? Path.Combine("mbdump", name[Prefix.Length..]) : null;
    }

    private static async Task<long> WriteAsync(TarEntry entry, string path, CancellationToken cancellationToken)
    {
        await using var output = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20, useAsync: true);
        if (entry.DataStream is not { } data)
        {
            return entry.Length == 0 ? 0 : throw new JobFailedException(JobErrorCodes.ArchiveInvalid, $"{entry.Name} has no data.");
        }
        var buffer = new byte[1 << 20];
        long written = 0;
        int read;
        while ((read = await data.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            written += read;
            if (written > entry.Length) throw new JobFailedException(JobErrorCodes.ArchiveInvalid, $"{entry.Name} is longer than its header says.");
            await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
        }

        // A cut-off archive ends a member early; a short table file would make the import delete rows (review 4.1, M2).
        if (written != entry.Length) throw new JobFailedException(JobErrorCodes.ArchiveInvalid, $"{entry.Name} is shorter than its header says.");
        return written;
    }

    [GeneratedRegex(@"CREATE UNLOGGED TABLE mb_raw\.(?<name>[a-z0-9_]+) ", RegexOptions.CultureInvariant)]
    private static partial Regex MbRawTable();
}
