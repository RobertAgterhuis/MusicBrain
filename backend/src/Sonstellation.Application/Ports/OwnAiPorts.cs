using Sonstellation.Domain.Common;
using Sonstellation.Domain.Personal;

namespace Sonstellation.Application.Ports;

/// <summary>D-57: what is known of a user's own AI key without the key — where it was entered for, its hint and when it was stored.</summary>
public sealed record OwnAiKeyRecord(AiKeyBinding Binding, string? Hint, DateTimeOffset SetAt);

/// <summary>
/// D-57: a user's own AI key and monthly cap in schema <c>personal</c> (forced row-level security, as every personal store). This port
/// manages them; <b>no method here returns a key</b> — the only way to one is <see cref="ICallerAiKey"/>.
/// </summary>
public interface IOwnAiStore
{
    Task<OwnAiKeyRecord?> GetKeyAsync(UserId owner, CancellationToken cancellationToken);

    /// <summary>Encrypts <paramref name="key"/> for <paramref name="owner"/> and <paramref name="binding"/> and stores it, replacing an earlier one.</summary>
    Task SetKeyAsync(UserId owner, AiKeyBinding binding, Secret key, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>False when there was no key.</summary>
    Task<bool> RemoveKeyAsync(UserId owner, CancellationToken cancellationToken);

    /// <summary>The monthly cap the user chose, or null when they never did (the default applies).</summary>
    Task<decimal?> GetMonthlyCapAsync(UserId owner, CancellationToken cancellationToken);

    Task SetMonthlyCapAsync(UserId owner, decimal capEur, DateTimeOffset now, CancellationToken cancellationToken);
}

/// <summary>The asker's own AI account as a model call needs it: whether their key may be used now, and their monthly cap.</summary>
public sealed record CallerAi(OwnAiKeyState KeyState, decimal MonthlyCapEur);

/// <summary>
/// D-57, the core rule: <b>the solution never uses another user's key.</b> This is the only port that yields an AI key, and it takes no user:
/// the implementation reads the caller from the validated token (<see cref="ICurrentUser"/>) and the row under that caller's row-level
/// security, so there is no way to ask for somebody else's key — neither by mistake in a use case nor through the database. There is no
/// installation key to fall back on.
/// </summary>
public interface ICallerAiKey
{
    /// <summary>The caller's key state for <paramref name="binding"/> and their cap; null for an anonymous caller. Reads no key.</summary>
    Task<CallerAi?> GetAsync(AiKeyBinding binding, CancellationToken cancellationToken);

    /// <summary>
    /// The caller's own key, only when it was entered for exactly <paramref name="binding"/> (rule own-ai-key-v1); otherwise null. Called at
    /// the moment of a model call and never else; the value never passes through an endpoint, a log or a trace.
    /// </summary>
    Task<Secret?> RevealAsync(AiKeyBinding binding, CancellationToken cancellationToken);
}
