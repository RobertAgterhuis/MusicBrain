namespace Sonstellation.Infrastructure.Ingest.MusicBrainz;

/// <summary>
/// An extracted MusicBrainz dump directory (D-11): `mbdump/&lt;table&gt;` files in PostgreSQL COPY text format, plus TIMESTAMP and
/// SCHEMA_SEQUENCE. Extraction (tar -xjf) happens outside the pipeline; checksums are verified at download.
/// </summary>
internal sealed class MusicBrainzDump
{
    private MusicBrainzDump(string root, string timestamp, string schemaSequence)
    {
        Root = root;
        Timestamp = timestamp;
        SchemaSequence = schemaSequence;
    }

    public string Root { get; }

    /// <summary>The dump's own timestamp, e.g. "2026-12-02 00:22:33.123+00"; the source version of the import run.</summary>
    public string Timestamp { get; }

    public string SchemaSequence { get; }

    public static MusicBrainzDump Open(string root)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        if (!Directory.Exists(Path.Combine(root, "mbdump"))) throw new DirectoryNotFoundException($"No mbdump/ folder in '{root}'.");
        return new MusicBrainzDump(root, ReadMarker(root, "TIMESTAMP"), ReadMarker(root, "SCHEMA_SEQUENCE"));
    }

    public string TablePath(string table)
    {
        var path = Path.Combine(Root, "mbdump", table);
        return File.Exists(path) ? path : throw new FileNotFoundException($"Dump table file missing: mbdump/{table}", path);
    }

    /// <summary>Number of columns in the first row (tab-separated); 0 for an empty table.</summary>
    public static int ColumnCount(string tablePath)
    {
        using var reader = new StreamReader(tablePath);
        var first = reader.ReadLine();
        return first is null ? 0 : first.Count(c => c == '\t') + 1;
    }

    private static string ReadMarker(string root, string name)
    {
        var path = Path.Combine(root, name);
        return File.Exists(path) ? File.ReadAllText(path).Trim() : throw new FileNotFoundException($"Dump marker missing: {name}", path);
    }
}
