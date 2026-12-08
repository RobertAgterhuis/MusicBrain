namespace Sonstellation.Infrastructure.Ingest;

/// <summary>How far a pipeline is in the files it reads: bytes read of the bytes to read, or no total while it does set-based SQL.</summary>
public readonly record struct ImportReading(long BytesDone, long? BytesTotal);

/// <summary>
/// Where a pipeline says how far its file-reading stage is (clean-install rehearsal: the Discogs import read its dump for nine minutes
/// without a sign of life). The pipeline counts the bytes it reads from the source files; whoever shows progress (the import job) reads
/// the meter on its own clock, so the pipeline never waits for a report. Stages without files have no total: an honest "busy, no
/// percentage" instead of a bar that stands still. Safe to read from another thread than the one that counts.
/// </summary>
public sealed class ImportMeter(Action<ImportReading>? onChange = null)
{
    private const long NoTotal = -1;

    private long _done;
    private long _total = NoTotal;

    /// <summary>The reading now. Never more done than the total: a file that grew while it was read still ends at 100 %.</summary>
    public ImportReading Reading
    {
        get
        {
            var total = Interlocked.Read(ref _total);
            return total == NoTotal ? new ImportReading(0, null) : new ImportReading(Math.Min(Interlocked.Read(ref _done), total), total);
        }
    }

    /// <summary>A file-reading stage starts: <paramref name="totalBytes"/> will be read (compressed bytes for a compressed file).</summary>
    public void Begin(long totalBytes)
    {
        Interlocked.Exchange(ref _done, 0);
        Interlocked.Exchange(ref _total, Math.Max(0, totalBytes));
        onChange?.Invoke(Reading);
    }

    /// <summary>Bytes read since the last call. Ignored outside a file-reading stage.</summary>
    public void Add(long bytes)
    {
        if (bytes <= 0 || Interlocked.Read(ref _total) == NoTotal) return;
        Interlocked.Add(ref _done, bytes);
        onChange?.Invoke(Reading);
    }

    /// <summary>The file-reading stage is over: what follows has no percentage.</summary>
    public void End()
    {
        Interlocked.Exchange(ref _total, NoTotal);
        Interlocked.Exchange(ref _done, 0);
        onChange?.Invoke(Reading);
    }
}
