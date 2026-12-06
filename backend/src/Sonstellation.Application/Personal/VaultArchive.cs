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

    /// <summary>FR-097: an uploaded ZIP is refused whole beyond these (zip-bomb and size guards).</summary>
    public const int MaxUploadBytes = 8 * 1024 * 1024;

    public const int MaxEntries = 1_000;
    public const long MaxTotalBytes = 32L * 1024 * 1024;

    /// <summary>A single file larger than this when unpacked is reported, not read.</summary>
    public const int MaxEntryBytes = 256 * 1024;

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>
    /// FR-097: the files of an uploaded vault, in archive order, each with its text or the problem that kept it unread (<c>unsafePath</c>,
    /// <c>tooLarge</c>, <c>notText</c>). Nothing is written to disk. Sizes are counted while unpacking, never taken from the archive's own
    /// headers. Throws <see cref="VaultArchiveException"/> for a file that is no ZIP, too many entries or too much unpacked data.
    /// </summary>
    public static IReadOnlyList<VaultUploadFile> Read(byte[] zip)
    {
        ArgumentNullException.ThrowIfNull(zip);
        if (zip.Length > MaxUploadBytes) throw new VaultArchiveException("tooLarge");
        try
        {
            using var archive = new ZipArchive(new MemoryStream(zip, writable: false), ZipArchiveMode.Read, leaveOpen: false, entryNameEncoding: Utf8);
            if (archive.Entries.Count > MaxEntries) throw new VaultArchiveException("tooManyFiles");
            var files = new List<VaultUploadFile>();
            long total = 0;
            var buffer = new byte[MaxEntryBytes + 1];
            foreach (var entry in archive.Entries)
            {
                var path = entry.FullName;
                if (path.EndsWith('/')) continue; // a folder
                if (!IsSafePath(path))
                {
                    files.Add(new VaultUploadFile(path, null, "unsafePath"));
                    continue;
                }

                using var stream = entry.Open();
                var read = 0;
                int n;
                while (read < buffer.Length && (n = stream.Read(buffer, read, buffer.Length - read)) > 0) read += n;
                total += read;
                if (total > MaxTotalBytes) throw new VaultArchiveException("tooLarge");
                if (read > MaxEntryBytes)
                {
                    files.Add(new VaultUploadFile(path, null, "tooLarge"));
                    continue;
                }

                string? text;
                try
                {
                    text = StrictUtf8.GetString(buffer, 0, read);
                }
                catch (DecoderFallbackException)
                {
                    text = null;
                }

                files.Add(text is null ? new VaultUploadFile(path, null, "notText") : new VaultUploadFile(path, text, null));
            }

            return files;
        }
        catch (Exception e) when (IsUnreadableArchive(e))
        {
            throw new VaultArchiveException("notAZip");
        }
    }

    /// <summary>Not a ZIP, or one with encrypted entries or a compression method this runtime does not read (security review 3.10, L4).</summary>
    public static bool IsUnreadableArchive(Exception error) => error is InvalidDataException or NotSupportedException or IOException;

    /// <summary>
    /// A relative path without parent steps, drive letters, backslashes, or control, text-direction or invisible format characters (zip-slip
    /// shapes are reported, never followed; names cannot pose as other names in the report: security review 3.10, L5).
    /// </summary>
    public static bool IsSafePath(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return path.Length is > 0 and <= 512
            && path[0] != '/'
            && !path.Contains('\\', StringComparison.Ordinal)
            && !path.Contains(':', StringComparison.Ordinal)
            && !PersonalText.HasUnsafeCharacters(path, multiline: false)
            && path.Split('/').All(segment => segment is not ("" or "." or ".."));
    }
}

/// <summary>One file of an uploaded vault: its text, or the problem that kept it unread.</summary>
public sealed record VaultUploadFile(string Path, string? Content, string? Problem);

/// <summary>The upload as a whole is refused (<see cref="Code"/>: notAZip, tooLarge, tooManyFiles); nothing was imported.</summary>
public sealed class VaultArchiveException(string code) : Exception($"Vault upload refused: {code}")
{
    public string Code { get; } = code;
}
