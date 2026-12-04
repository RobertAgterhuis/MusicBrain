namespace Sonstellation.Domain.Catalog;

public enum ImportRunState
{
    Requested,
    Processing,
    Completed,
    Failed,
}

/// <summary>Kit rule 17: an ingest run is a small, fixed state machine; every transition is logged (ADR 0014).</summary>
public static class ImportRunStates
{
    public static bool CanMove(ImportRunState from, ImportRunState to) => (from, to) switch
    {
        (ImportRunState.Requested, ImportRunState.Processing) => true,
        (ImportRunState.Requested, ImportRunState.Failed) => true,
        (ImportRunState.Processing, ImportRunState.Completed) => true,
        (ImportRunState.Processing, ImportRunState.Failed) => true,
        _ => false,
    };
}

/// <summary>A hash over the completed import runs in effect; part of every ETag and of the narration cache key (NFR-02, AI-05).</summary>
public readonly record struct DataVersion(string Value);
