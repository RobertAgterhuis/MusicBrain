using System.Globalization;
using Sonstellation.Domain.Common;

namespace Sonstellation.Domain.Personal;

/// <summary>Text a person writes that others may read (a shared map): no control characters, no text-direction controls and no invisible format characters.</summary>
public static class PersonalText
{
    public const string UnsafeMessage = "No control or text-direction characters.";

    /// <summary>Bidirectional embedding, override and isolate controls (U+202A–U+202E, U+2066–U+2069): they can make text read differently.</summary>
    public static bool IsDirectionControl(char c) => c is >= '\u202A' and <= '\u202E' or >= '\u2066' and <= '\u2069';

    /// <summary>
    /// Invisible format characters (Unicode category Cf: zero-width space, LRM/RLM, the Arabic letter mark, BOM, …) can make a name or link read
    /// differently. Allowed: the zero-width non-joiner and joiner (needed in Persian, Indic scripts and emoji) and the soft hyphen (harmless,
    /// common in pasted text).
    /// </summary>
    public static bool IsInvisibleFormat(char c) =>
        CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.Format && c is not ('\u200C' or '\u200D' or '\u00AD');

    /// <summary>True when the text holds a control character (line breaks and tabs allowed only when <paramref name="multiline"/>), a direction control or an invisible format character.</summary>
    public static bool HasUnsafeCharacters(string text, bool multiline)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text.Any(c => IsDirectionControl(c) || IsInvisibleFormat(c) || (char.IsControl(c) && !(multiline && c is '\n' or '\r' or '\t')));
    }
}

/// <summary>
/// FR-092, rule note-v1: one Markdown note per owner and target (an artist, a release group or a relation), at most 10,000 characters,
/// versioned (the newest <see cref="KeptVersions"/> versions kept). The text is stored as written; it is rendered sanitised (no raw HTML, no images, safe links only) by the web tier.
/// </summary>
public static class NoteRules
{
    public const string Version = "note-v1";
    public const int MaxBody = 10_000;

    /// <summary>Saved versions kept per note (the newest; older ones are removed when a save adds one), so history cannot grow without bound.</summary>
    public const int KeptVersions = 50;

    public static bool IsTarget(EntityKind kind) => kind is EntityKind.Artist or EntityKind.ReleaseGroup or EntityKind.Relation;

    public static IReadOnlyList<(string Field, string Message)> Validate(string? body)
    {
        var text = body ?? "";
        if (text.Trim().Length == 0) return [("body", "A note needs text; delete the note instead.")];
        if (text.Length > MaxBody) return [("body", $"At most {MaxBody} characters.")];
        return PersonalText.HasUnsafeCharacters(text, multiline: true) ? [("body", PersonalText.UnsafeMessage)] : [];
    }
}
