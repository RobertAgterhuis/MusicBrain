using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using Npgsql;
using NpgsqlTypes;
using Sonstellation.Domain.Catalog;
using Sonstellation.Infrastructure.Ingest.MusicBrainz;

namespace Sonstellation.Infrastructure.Ingest.Discogs;

/// <summary>
/// ADR 0017 (D-27): imports the musical credits of a Discogs monthly releases dump (CC0) as artist-level <c>credit</c> relations between
/// artists the catalog already has. Stages: prepare (identifier map) → stage (stream the dump, keep resolvable credits) → project → apply →
/// analyse → finalise. Desired-state and idempotent like the other pipelines; run it after a MusicBrainz import, because it resolves Discogs ids
/// through the artists' MusicBrainz links (R-04). The source version is the dump's date and the SHA-256 of the file as read.
/// </summary>
public sealed partial class DiscogsPipeline(NpgsqlDataSource dataSource, ImportRunLogFactory runs, ILogger<DiscogsPipeline> logger)
{
    public const string PipelineVersion = "dc-pipeline-v2+" + DiscogsCreditRole.RuleVersion + "+discogs-credit-filter-v1+confidence-rules.v1";

    public const string SourceName = "Discogs";

    private const long LockKey = 0x5345_4E47_4443; // "SENGDC"

    /// <summary>The catalogue table the apply script writes; stage "analyse" vacuums and analyses exactly this (tested).</summary>
    internal static readonly IReadOnlyList<string> CatalogTables = ["catalog.relation"];

    public Task<ImportResult> RunAsync(string releasesDump, CancellationToken cancellationToken) =>
        RunAsync(releasesDump, ImportOptions.Default, cancellationToken);

    public async Task<ImportResult> RunAsync(string releasesDump, ImportOptions options, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(releasesDump);
        ArgumentNullException.ThrowIfNull(options);
        var dumpName = DumpName(releasesDump);

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        if (!await IngestSql.TryLockAsync(connection, LockKey, cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException("Another Discogs import is running (advisory lock held).");
        }

        await using var log = runs.Create();
        var runId = await log.Run.RequestAsync(SourceName, dumpName, PipelineVersion, cancellationToken).ConfigureAwait(false);
        try
        {
            await log.Run.MoveAsync(runId, ImportRunState.Processing, "stage", null, null, cancellationToken).ConfigureAwait(false);
            await IngestSql.ExecuteAsync(connection, EmbeddedSql.Read("Ingest/Discogs/prepare.sql"), cancellationToken).ConfigureAwait(false);
            var known = await KnownIdsAsync(connection, cancellationToken).ConfigureAwait(false);
            var (credits, sha) = await StageAsync(connection, releasesDump, known, options.Meter, cancellationToken).ConfigureAwait(false);
            LogStaged(logger, credits, known.Count);

            await log.Run.StageAsync(runId, "project", cancellationToken).ConfigureAwait(false);
            await IngestSql.SetParametersAsync(connection, runId, MusicBrainzPipeline.RelationNamespace, cancellationToken).ConfigureAwait(false);
            await IngestSql.ExecuteAsync(connection, EmbeddedSql.Read("Ingest/Discogs/project.sql"), cancellationToken).ConfigureAwait(false);

            await log.Run.StageAsync(runId, "apply", cancellationToken).ConfigureAwait(false);
            var counts = await IngestSql.ApplyAsync(connection, EmbeddedSql.Read("Ingest/Discogs/apply.sql"), "dc_stage.apply_count", options,
                cancellationToken).ConfigureAwait(false);

            await log.Run.StageAsync(runId, "analyse", cancellationToken).ConfigureAwait(false);
            await IngestSql.AnalyseAsync(connection, CatalogTables, cancellationToken).ConfigureAwait(false);

            await log.Run.StageAsync(runId, "finalise", cancellationToken).ConfigureAwait(false);
            var sourceVersion = $"dc-{dumpName}-{sha[..16]}.{Hash8(PipelineVersion)}";
            var catalogVersion = await CatalogVersions.SetAsync(connection, SourceName, sourceVersion, cancellationToken).ConfigureAwait(false);
            await IngestSql.ExecuteAsync(connection, "DROP SCHEMA IF EXISTS dc_stage CASCADE", cancellationToken).ConfigureAwait(false);

            await log.Run.MoveAsync(runId, ImportRunState.Completed, "finalise", null, counts, cancellationToken).ConfigureAwait(false);
            return new ImportResult(runId, ImportRunState.Completed, catalogVersion, counts);
        }
#pragma warning disable CA1031 // A failed run must always be recorded as Failed, whatever the exception; it is rethrown.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            LogFailed(logger, ex, runId);
            await log.Run.MoveAsync(runId, ImportRunState.Failed, null, $"{ex.GetType().Name}: {ex.Message}", null, CancellationToken.None)
                .ConfigureAwait(false);
            throw;
        }
        finally
        {
            await IngestSql.UnlockAsync(connection, LockKey).ConfigureAwait(false);
        }
    }

    /// <summary>"discogs_20261201_releases.xml.gz" → "20261201"; any other file name is refused (the date is part of the version).</summary>
    internal static string DumpName(string path)
    {
        var match = DumpFile().Match(Path.GetFileName(path));
        if (!match.Success) throw new ArgumentException("Expected a Discogs releases dump named discogs_YYYYMMDD_releases.xml[.gz].", nameof(path));
        return match.Groups[1].Value;
    }

    private static async Task<HashSet<long>> KnownIdsAsync(NpgsqlConnection connection, CancellationToken cancellationToken)
    {
        var ids = new HashSet<long>();
        await using var command = new NpgsqlCommand("SELECT discogs_id FROM dc_stage.discogs_artist", connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false)) ids.Add(reader.GetInt64(0));
        return ids;
    }

    /// <summary>Streams the dump into <c>dc_stage.credit</c>. The <paramref name="meter"/> counts the bytes read from the file (compressed, for a <c>.gz</c>) of its length: the only stage of this pipeline with a percentage.</summary>
    private static async Task<(long Credits, string Sha256)> StageAsync(
        NpgsqlConnection connection, string path, HashSet<long> known, ImportMeter? meter, CancellationToken cancellationToken)
    {
        try
        {
            return await ReadDumpAsync(connection, path, known, meter, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            meter?.End();
        }
    }

    private static async Task<(long Credits, string Sha256)> ReadDumpAsync(
        NpgsqlConnection connection, string path, HashSet<long> known, ImportMeter? meter, CancellationToken cancellationToken)
    {
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        long credits = 0;
        await using (var file = File.OpenRead(path))
        await using (var hashing = new HashingReadStream(file, sha, meter))
        await using (var dump = path.EndsWith(".gz", StringComparison.OrdinalIgnoreCase)
            ? (Stream)new System.IO.Compression.GZipStream(hashing, System.IO.Compression.CompressionMode.Decompress)
            : hashing)
        await using (var copy = await connection.BeginBinaryImportAsync(
            "COPY dc_stage.credit (release_id, master_id, year, credited, main, category) FROM STDIN (FORMAT BINARY)", cancellationToken)
            .ConfigureAwait(false))
        {
            meter?.Begin(file.Length);
            await foreach (var c in DiscogsReleaseReader.ReadAsync(dump, known.Contains, cancellationToken).ConfigureAwait(false))
            {
                await copy.StartRowAsync(cancellationToken).ConfigureAwait(false);
                await copy.WriteAsync(c.ReleaseId, NpgsqlDbType.Bigint, cancellationToken).ConfigureAwait(false);
                if (c.MasterId is { } m) await copy.WriteAsync(m, NpgsqlDbType.Bigint, cancellationToken).ConfigureAwait(false);
                else await copy.WriteNullAsync(cancellationToken).ConfigureAwait(false);
                if (c.Year is { } y) await copy.WriteAsync(y, NpgsqlDbType.Smallint, cancellationToken).ConfigureAwait(false);
                else await copy.WriteNullAsync(cancellationToken).ConfigureAwait(false);
                await copy.WriteAsync(c.Credited, NpgsqlDbType.Bigint, cancellationToken).ConfigureAwait(false);
                await copy.WriteAsync(c.Main, NpgsqlDbType.Bigint, cancellationToken).ConfigureAwait(false);
                await copy.WriteAsync(c.Category.ToString().ToLowerInvariant(), NpgsqlDbType.Text, cancellationToken).ConfigureAwait(false);
                credits++;
            }

            await copy.CompleteAsync(cancellationToken).ConfigureAwait(false);
            // Read to the end so the hash covers the whole file, whatever trails the last release.
            await dump.CopyToAsync(Stream.Null, cancellationToken).ConfigureAwait(false);
        }

        return (credits, Convert.ToHexStringLower(sha.GetHashAndReset()));
    }

    private static string Hash8(string text) => Convert.ToHexStringLower(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text)))[..8];

    [GeneratedRegex(@"^discogs_([0-9]{8})_releases\.xml(\.gz)?$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex DumpFile();

    [LoggerMessage(Level = LogLevel.Information, Message = "Staged {Credits} Discogs credits between {Known} resolvable artists")]
    private static partial void LogStaged(ILogger logger, long credits, int known);

    [LoggerMessage(Level = LogLevel.Error, Message = "Discogs import run {RunId} failed")]
    private static partial void LogFailed(ILogger logger, Exception exception, Guid runId);

    /// <summary>A read-only pass-through that feeds every byte read into a hash, and counts it on the meter.</summary>
    private sealed class HashingReadStream(Stream inner, IncrementalHash hash, ImportMeter? meter) : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count)
        {
            var n = inner.Read(buffer, offset, count);
            hash.AppendData(buffer, offset, n);
            meter?.Add(n);
            return n;
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            var n = await inner.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            hash.AppendData(buffer.Span[..n]);
            meter?.Add(n);
            return n;
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
