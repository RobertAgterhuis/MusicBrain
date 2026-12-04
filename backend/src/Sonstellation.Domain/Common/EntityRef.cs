namespace Sonstellation.Domain.Common;

public enum EntityKind
{
    Artist,
    ReleaseGroup,
    Release,
    Recording,
    Label,
    Relation,
}

/// <summary>Points at any node or edge of the source graph; used by notes, personal links, trails and narration evidence.</summary>
public readonly record struct EntityRef(EntityKind Kind, Guid Id);
