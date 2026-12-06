using System.Security.Cryptography;
using System.Text;

namespace Sonstellation.Domain.Narration;

/// <summary>
/// AI-05 / ADR 0007 §6: the deterministic cache key of a narration. Same subject, data version, provider, model, prompt version and language →
/// same key → the stored segments are replayed instead of calling a model (NFR-02). The path id already carries the query and the data
/// version; the data version is part of the key on its own as well, so the key stays correct for subjects without one.
/// </summary>
public readonly record struct NarrationCacheKey(string Value)
{
    public static NarrationCacheKey For(string kind, string subject, string dataVersion, string provider, string model, string promptVersion,
        string language)
    {
        // One field per line, in a fixed order; a line break inside a field would make two keys collide, so it is refused.
        string[] fields = [kind, subject, dataVersion, provider, model, promptVersion, language];
        foreach (var field in fields)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(field);
            if (field.Contains('\n', StringComparison.Ordinal)) throw new ArgumentException("A cache-key field cannot contain a line break.");
        }

        var canonical = "narration-cache-key-v1\n" + string.Join('\n', fields);
        return new NarrationCacheKey(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonical))));
    }

    public override string ToString() => Value;
}
