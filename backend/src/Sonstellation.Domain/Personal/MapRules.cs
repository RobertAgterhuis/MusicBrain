using System.Text.RegularExpressions;
using Sonstellation.Domain.Common;

namespace Sonstellation.Domain.Personal;

/// <summary>
/// Rule <c>trail-session-v1</c> (FR-091): a signed-in visit to an artist page is a step of the current trail. A step continues the latest trail
/// when that trail is not kept as a map, its last step is at most <see cref="SessionGap"/> ago and it has room; otherwise a new trail starts.
/// The same artist twice in a row is one step.
/// </summary>
public static class TrailRules
{
    public const string Version = "trail-session-v1";
    public static readonly TimeSpan SessionGap = TimeSpan.FromMinutes(30);
    public const int MaxSteps = 500;

    public static bool Continues(TrailHead? latest, DateTimeOffset now) =>
        latest is { KeptAsMap: false } t && t.StepCount < MaxSteps && now >= t.LastStepAt && now - t.LastStepAt <= SessionGap;

    public static bool IsRepeat(TrailHead latest, EntityRef entity) => latest.LastEntity == entity;
}

/// <summary>What the trail rule needs to know about the latest trail.</summary>
public sealed record TrailHead(Guid Id, DateTimeOffset LastStepAt, int StepCount, EntityRef LastEntity, bool KeptAsMap);

/// <summary>Rule <c>trail-retention-v1</c> (NFR-06, D-38): a trail not kept as a map is deleted once its last step is older than 90 days.</summary>
public static class TrailRetention
{
    public const string Version = "trail-retention-v1";
    public static readonly TimeSpan Keep = TimeSpan.FromDays(90);

    public static DateTimeOffset CutoffAt(DateTimeOffset now) => now - Keep;
}

/// <summary>FR-091: what makes a valid map. Names and descriptions are trimmed; nodes are distinct artists in the user's order.</summary>
public static class MapRules
{
    public const int MaxName = 100;
    public const int MaxDescription = 1000;
    public const int MaxNodes = 200;
    public const string UnsafeText = "No control or text-direction characters.";

    /// <summary>Bidirectional embedding, override and isolate controls (U+202A–U+202E, U+2066–U+2069): they can make a shared map's text read differently.</summary>
    public static bool IsDirectionControl(char c) => c is >= '\u202A' and <= '\u202E' or >= '\u2066' and <= '\u2069';

    public static IReadOnlyList<(string Field, string Message)> Validate(string? name, string? description, IReadOnlyList<Guid> artists)
    {
        ArgumentNullException.ThrowIfNull(artists);
        var errors = new List<(string, string)>();
        var trimmed = name?.Trim() ?? "";
        if (trimmed.Length == 0) errors.Add(("name", "A map needs a name."));
        else if (trimmed.Length > MaxName) errors.Add(("name", $"At most {MaxName} characters."));
        else if (trimmed.Any(c => char.IsControl(c) || IsDirectionControl(c))) errors.Add(("name", UnsafeText));
        if ((description?.Trim().Length ?? 0) > MaxDescription) errors.Add(("description", $"At most {MaxDescription} characters."));
        else if (description is not null && description.Any(c => (char.IsControl(c) && c is not '\n' and not '\r' and not '\t') || IsDirectionControl(c)))
        {
            errors.Add(("description", UnsafeText));
        }

        if (artists.Count > MaxNodes) errors.Add(("artists", $"At most {MaxNodes} artists on a map."));
        if (artists.Distinct().Count() != artists.Count) errors.Add(("artists", "An artist can be on a map only once."));
        if (artists.Contains(Guid.Empty)) errors.Add(("artists", "Unknown artist."));
        return errors;
    }

    public static string? CleanDescription(string? description) => string.IsNullOrWhiteSpace(description) ? null : description.Trim();

    /// <summary>A trail kept as a map: its distinct artists in the order they were first visited, at most <see cref="MaxNodes"/>.</summary>
    public static IReadOnlyList<Guid> NodesFromTrail(IEnumerable<EntityRef> steps) =>
        [.. steps.Where(s => s.Kind == EntityKind.Artist).Select(s => s.Id).Distinct().Take(MaxNodes)];
}

/// <summary>
/// D-41: the secret of a read-only share link — 128 random bits, base64url without padding (22 characters). Generated from injected random
/// bytes (brief §7); parsing accepts only that shape, so a malformed token never reaches the database.
/// </summary>
public static partial class ShareToken
{
    public const int Bytes = 16;

    public static string From(ReadOnlySpan<byte> random)
    {
        if (random.Length != Bytes) throw new ArgumentException($"A share token needs exactly {Bytes} random bytes.", nameof(random));
        return Convert.ToBase64String(random).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    public static bool IsWellFormed(string? token) => token is not null && Shape().IsMatch(token);

    [GeneratedRegex("^[A-Za-z0-9_-]{21}[AQgw]$", RegexOptions.CultureInvariant)]
    private static partial Regex Shape();
}
