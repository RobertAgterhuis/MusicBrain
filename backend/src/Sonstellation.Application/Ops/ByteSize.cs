using System.Globalization;

namespace Sonstellation.Application.Ops;

/// <summary>
/// A size as a person reads it in a job's log and error lines: decimal (SI) units, 1 GB = 10^9 bytes, the same as the web tier's
/// <c>formatBytes</c> shows on the setup and admin screens. One decimal from MB up, none below; English notation (the log is English).
/// A limit a rule defines in binary (64 MiB, 2 GiB) is shown as its real size in these units, never as a binary value labelled MB or GB.
/// </summary>
public static class ByteSize
{
    private static readonly string[] Units = ["B", "kB", "MB", "GB", "TB"];

    /// <summary>"0 B", "999 B", "1 kB", "67.1 MB", "7.8 GB", "1200.0 TB"; a negative size reads as 0.</summary>
    public static string Format(long bytes)
    {
        decimal value = Math.Max(0, bytes);
        var unit = 0;
        // The rounded value decides the unit, so 999,960,000 bytes read "1.0 GB" and never "1000.0 MB".
        while (unit < Units.Length - 1 && Rounded(value, unit) >= 1000)
        {
            value /= 1000;
            unit++;
        }

        return Rounded(value, unit).ToString(unit < 2 ? "0" : "0.0", CultureInfo.InvariantCulture) + " " + Units[unit];
    }

    private static decimal Rounded(decimal value, int unit) => Math.Round(value, unit < 2 ? 0 : 1, MidpointRounding.AwayFromZero);
}
