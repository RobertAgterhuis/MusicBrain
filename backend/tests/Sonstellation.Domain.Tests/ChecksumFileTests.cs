using Sonstellation.Domain.Ops;

namespace Sonstellation.Domain.Tests;

/// <summary>Rule checksum-file-v1 on the lists MusicBrainz and Discogs actually publish (fetched 2026-12-06, committed under Fixtures/).</summary>
public sealed class ChecksumFileTests
{
    private static string Fixture(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Checksums", name));

    [Fact]
    public void Reads_the_musicbrainz_sha256sums_in_binary_mode()
    {
        var entries = ChecksumFile.Parse(Fixture("musicbrainz-20261205-002220-SHA256SUMS"));

        Assert.NotNull(entries);
        Assert.Equal(10, entries.Count);
        Assert.Equal("ac85f2364836bc00121aa1a01b7a3d49ea07b21a407a36924c42526337990119", entries["mbdump.tar.bz2"]);
        Assert.Equal("6ede99da230f092b8a5fcc91a655bd26c78d710fd5cb9300178edfa55ccaa136", entries["mbdump-derived.tar.bz2"]);
    }

    [Fact]
    public void Reads_the_discogs_checksum_list()
    {
        var entries = ChecksumFile.Parse(Fixture("discogs_20261201_CHECKSUM.txt"));

        Assert.NotNull(entries);
        Assert.Equal(4, entries.Count);
        Assert.Equal("7e3325632e7b4ca0e14dc6b8208ee372f857f2c68fc3e6961d23e411309267bb", entries["discogs_20261201_releases.xml.gz"]);
    }

    [Fact]
    public void Refuses_the_musicbrainz_md5_list() => Assert.Null(ChecksumFile.Parse(Fixture("musicbrainz-20261205-002220-MD5SUMS")));

    [Fact]
    public void Reads_text_mode_crlf_and_upper_case_hashes()
    {
        var hash = new string('A', 64);
        var entries = ChecksumFile.Parse($"{hash}  a.gz\r\n\r\n{new string('b', 64)} *b.gz\r\n");

        Assert.NotNull(entries);
        Assert.Equal(new string('a', 64), entries["a.gz"]);
        Assert.Equal(new string('b', 64), entries["b.gz"]);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("\n\n")]
    [InlineData("not a checksum line")]
    [InlineData("0000000000000000000000000000000000000000000000000000000000000000")] // no name
    [InlineData("000000000000000000000000000000000000000000000000000000000000000 a.gz")] // 63 digits
    [InlineData("00000000000000000000000000000000000000000000000000000000000000000 a.gz")] // 65 digits
    [InlineData("000000000000000000000000000000000000000000000000000000000000000g a.gz")]
    [InlineData("0000000000000000000000000000000000000000000000000000000000000000 ../etc/passwd")]
    [InlineData("0000000000000000000000000000000000000000000000000000000000000000 dir/a.gz")]
    [InlineData("0000000000000000000000000000000000000000000000000000000000000000 ..")]
    [InlineData("0000000000000000000000000000000000000000000000000000000000000000 .")]
    [InlineData("0000000000000000000000000000000000000000000000000000000000000000 a.gz trailing")]
    [InlineData(" 0000000000000000000000000000000000000000000000000000000000000000 a.gz")]
    [InlineData("0000000000000000000000000000000000000000000000000000000000000000 a.gz\n1111111111111111111111111111111111111111111111111111111111111111 a.gz")]
    [InlineData("0000000000000000000000000000000000000000000000000000000000000000 a.gz\ngarbage")]
    public void Refuses_anything_that_is_not_a_clean_sha256_list(string? text) => Assert.Null(ChecksumFile.Parse(text));

    [Fact]
    public void Refuses_an_oversized_list()
    {
        var line = new string('0', 64) + " a.gz\n";
        var text = string.Concat(Enumerable.Repeat(line, ChecksumFile.MaxLength / line.Length + 1));

        Assert.Null(ChecksumFile.Parse(text));
        Assert.NotNull(ChecksumFile.Parse(line + new string('\n', ChecksumFile.MaxLength - line.Length)));
    }

    [Fact]
    public void Matches_ignores_case_only()
    {
        Assert.True(ChecksumFile.Matches("abcdef", "ABCDEF"));
        Assert.False(ChecksumFile.Matches("abcdef", "abcdee"));
        Assert.Throws<ArgumentNullException>(() => ChecksumFile.Matches(null!, "a"));
        Assert.Throws<ArgumentNullException>(() => ChecksumFile.Matches("a", null!));
    }
}
