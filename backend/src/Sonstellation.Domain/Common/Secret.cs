using System.Security.Cryptography;
using System.Text;

namespace Sonstellation.Domain.Common;

/// <summary>
/// ADR 0009 §3: a secret value that never renders. <see cref="ToString"/> returns <c>***</c>, it has no public properties (so a serializer writes
/// nothing of it), and the value is only reachable through <see cref="Reveal"/>, which adapters call at the moment of use.
/// </summary>
public sealed class Secret : IEquatable<Secret>
{
    /// <summary>A secret of at least this many characters shows its last four as a hint; shorter ones show nothing (ADR 0009 §3).</summary>
    public const int HintMinimumLength = 20;

    /// <summary>Longest value accepted; API keys and client secrets are far shorter.</summary>
    public const int MaxLength = 4096;

    private readonly string _value;

    private Secret(string value) => _value = value;

    /// <summary>Wraps a value; surrounding white space (copy-paste) is removed. Empty or over-long values are rejected.</summary>
    public static Secret Create(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var trimmed = value.Trim();
        if (trimmed.Length == 0) throw new ArgumentException("A secret cannot be empty.", nameof(value));
        if (trimmed.Length > MaxLength) throw new ArgumentException($"A secret has at most {MaxLength} characters.", nameof(value));
        return new Secret(trimmed);
    }

    /// <summary>The plain value, for the adapter that sends it to its own service. Never log or return it.</summary>
    public string Reveal() => _value;

    /// <summary>Last four characters of a long secret, otherwise null.</summary>
    public string? Hint => _value.Length >= HintMinimumLength ? _value[^4..] : null;

    public override string ToString() => "***";

    /// <summary>Constant-time comparison, so an equality check does not leak how much of a value matched.</summary>
    public bool Equals(Secret? other) =>
        other is not null && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(_value), Encoding.UTF8.GetBytes(other._value));

    public override bool Equals(object? obj) => obj is Secret other && Equals(other);

    // A hash of the value would be a side channel for guessing it; all secrets share one bucket (only small sets are ever compared).
    public override int GetHashCode() => 0;
}
