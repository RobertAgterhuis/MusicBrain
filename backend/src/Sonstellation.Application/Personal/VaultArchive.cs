using System.IO.Compression;
using System.Text;
using Sonstellation.Domain.Personal;

namespace Sonstellation.Application.Personal;

/// <summary>
/// FR-096 / NFR-02: the vault as a ZIP whose bytes depend only on the files — entries in the given order under one folder, one fixed
/// timestamp, UTF-8 without a byte-order mark, the same compression level every time.
/// </summary>
public static class VaultArchive
{
    /// <summary>The earliest time a ZIP entry can carry (DOS date); every entry gets it so the bytes never depend on the clock.</summary>
    public static readonly DateTimeOffset EntryTime = new(1980, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    public static byte[] Zip(string folder, IReadOnlyList<VaultFile> files)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        ArgumentNullException.ThrowIfNull(files);
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true, entryNameEncoding: Utf8))
        {
            foreach (var file in files)
            {
                var entry = zip.CreateEntry($"{folder}/{file.Path}", CompressionLevel.Optimal);
                entry.LastWriteTime = EntryTime;
                using var stream = entry.Open();
                var bytes = Utf8.GetBytes(file.Content);
                stream.Write(bytes, 0, bytes.Length);
            }
        }

        return buffer.ToArray();
    }
}
