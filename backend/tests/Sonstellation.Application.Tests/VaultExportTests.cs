using System.IO.Compression;
using System.Text;
using Sonstellation.Application.Personal;
using Sonstellation.Domain.Personal;

namespace Sonstellation.Application.Tests;

/// <summary>FR-096 / NFR-02: the vault ZIP depends only on its files — order, one fixed time, UTF-8 without a byte-order mark.</summary>
public sealed class VaultExportTests
{
    private static readonly VaultFile[] Files = [new("index.md", "# Map\n"), new("sigur-ros--f6f2326f.md", "# Sigur Rós\n")];

    [Fact]
    public void The_same_files_give_the_same_bytes()
    {
        var first = VaultArchive.Zip("sonstellation-map", Files);
        Assert.Equal(first, VaultArchive.Zip("sonstellation-map", Files));
        Assert.NotEqual(first, VaultArchive.Zip("sonstellation-map", [.. Files.Reverse()]));
    }

    [Fact]
    public void Entries_keep_their_order_under_one_folder_with_one_fixed_time_and_no_byte_order_mark()
    {
        using var zip = new ZipArchive(new MemoryStream(VaultArchive.Zip("sonstellation-map", Files)), ZipArchiveMode.Read);
        Assert.Equal(["sonstellation-map/index.md", "sonstellation-map/sigur-ros--f6f2326f.md"], zip.Entries.Select(e => e.FullName));
        Assert.All(zip.Entries, e => Assert.Equal(VaultArchive.EntryTime.DateTime, e.LastWriteTime.DateTime));
        using var reader = new MemoryStream();
        using (var stream = zip.Entries[1].Open()) stream.CopyTo(reader);
        Assert.Equal(Encoding.UTF8.GetBytes("# Sigur Rós\n"), reader.ToArray());
    }

    [Fact]
    public void A_folder_and_files_are_required()
    {
        Assert.Throws<ArgumentException>(() => VaultArchive.Zip(" ", Files));
        Assert.Throws<ArgumentNullException>(() => VaultArchive.Zip("f", null!));
    }
}
