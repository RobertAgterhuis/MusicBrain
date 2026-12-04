namespace Sonstellation.Infrastructure.Ingest;

/// <summary>Reads the pipeline's SQL scripts, embedded in this assembly so the binary and its SQL can never drift apart.</summary>
internal static class EmbeddedSql
{
    public static string Read(string relativePath)
    {
        var name = "Sonstellation.Infrastructure." + relativePath.Replace('/', '.');
        using var stream = typeof(EmbeddedSql).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"Embedded SQL '{name}' not found.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
