using System.Text.RegularExpressions;

namespace Sonstellation.Infrastructure.Observability;

/// <summary>D-41: a share link's token is the authorisation to see a map, so it never reaches traces; replaced by a placeholder.</summary>
public static partial class TelemetryRedaction
{
    public static string? RedactShareTokens(string? value) => value is null ? null : Token().Replace(value, "$1{token}");

    [GeneratedRegex("""(/shared/(?:maps/)?)[A-Za-z0-9_-]{22}(?=$|[/?#\s"])""", RegexOptions.CultureInvariant)]
    private static partial Regex Token();
}
