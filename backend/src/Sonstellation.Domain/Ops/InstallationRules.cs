namespace Sonstellation.Domain.Ops;

/// <summary>D-49 / ADR 0018 §2: where a new installation is in its first-run setup.</summary>
public enum InstallationPhase
{
    NotStarted,
    InProgress,
    Completed,
}

/// <summary>
/// Rule <c>installation-v1</c> (ADR 0018 §2, §6): setup only moves forward, and once completed it never goes back (the database enforces the
/// same with a trigger). Staying in a phase is allowed, so a repeated request is harmless.
/// </summary>
public static class InstallationRules
{
    public const string Version = "installation-v1";

    public static bool CanMove(InstallationPhase from, InstallationPhase to) => to >= from;
}
