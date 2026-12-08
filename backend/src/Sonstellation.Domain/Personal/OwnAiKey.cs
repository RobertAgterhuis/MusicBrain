namespace Sonstellation.Domain.Personal;

/// <summary>
/// D-57: the provider endpoint a user's own AI key was entered for — the installation's provider (wire name) and, for an openai-compatible
/// provider, the base URL exactly as the administrator wrote it (empty for a provider with a fixed address).
/// </summary>
public sealed record AiKeyBinding(string Provider, string Endpoint)
{
    public static AiKeyBinding For(string provider, string? baseUrl)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(provider);
        return new AiKeyBinding(provider, baseUrl ?? "");
    }
}

public enum OwnAiKeyState
{
    /// <summary>The user has stored no key: no model is called for them.</summary>
    NotSet,

    /// <summary>The key was entered for the provider endpoint the installation uses now.</summary>
    Usable,

    /// <summary>The key was entered for another provider or base URL; it is never sent to the current one and must be entered again.</summary>
    OtherEndpoint,
}

/// <summary>
/// Rule <c>own-ai-key-v1</c> (D-57; Critical): a user's own key is used only for the provider endpoint it was entered for. When the
/// administrator changes the provider or the base URL, every stored key stops being usable at once — it never follows to a host its owner
/// has not seen (as the installation key did before, ADR 0009 §3). Also: what a key may look like, and the bounds of the user's own monthly cap.
/// </summary>
public static class OwnAiKey
{
    public const string RuleVersion = "own-ai-key-v1";

    /// <summary>Longest key accepted; the providers' keys are far shorter.</summary>
    public const int MaxLength = 500;

    /// <summary>The monthly cap of a user who never chose one (euro, estimated with the administrator's price table).</summary>
    public static decimal DefaultMonthlyCapEur => 5m;

    /// <summary>The highest cap a user may choose. A property, as the default: a decimal constant is inlined at every use, so its initialiser never runs and never counts as covered.</summary>
    public static decimal MaxMonthlyCapEur => 1_000m;

    public static OwnAiKeyState StateOf(AiKeyBinding? stored, AiKeyBinding current)
    {
        ArgumentNullException.ThrowIfNull(current);
        if (stored is null) return OwnAiKeyState.NotSet;
        return stored == current ? OwnAiKeyState.Usable : OwnAiKeyState.OtherEndpoint;
    }

    /// <summary>
    /// 1 to <see cref="MaxLength"/> visible ASCII characters, no spaces: the key travels in a request header, where a line break or a
    /// control character must never appear.
    /// </summary>
    public static bool IsWellFormed(string? key) =>
        !string.IsNullOrEmpty(key) && key.Length <= MaxLength && key.All(c => c is > ' ' and < '\u007f');

    /// <summary>Between zero (no model calls at all) and <see cref="MaxMonthlyCapEur"/>, in whole cents.</summary>
    public static bool IsValidCap(decimal capEur) => capEur >= 0 && capEur <= MaxMonthlyCapEur && decimal.Round(capEur, 2) == capEur;
}
