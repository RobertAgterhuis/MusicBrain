namespace Sonstellation.Domain.Ops;

/// <summary>D-49 / ADR 0018 §2: where a new installation is in its first-run setup.</summary>
public enum InstallationPhase
{
    NotStarted,
    InProgress,
    Completed,
}

/// <summary>
/// Rule <c>installation-v2</c> (ADR 0018 §2, §6; v1 had only the first part): setup only moves forward, and once completed it never goes back
/// (the database enforces the same with a trigger). Staying in a phase is allowed, so a repeated request is harmless. v2 adds adoption
/// (slice 4.2): an installation that never started setup but already holds a MusicBrainz import — every installation from before setup
/// existed — is completed at once, marked as adopted, so it never sees the setup screen.
/// </summary>
public static class InstallationRules
{
    public const string Version = "installation-v2";

    public static bool CanMove(InstallationPhase from, InstallationPhase to) => to >= from;

    public static bool ShouldAdopt(InstallationPhase phase, bool catalogueImported) => phase == InstallationPhase.NotStarted && catalogueImported;
}
