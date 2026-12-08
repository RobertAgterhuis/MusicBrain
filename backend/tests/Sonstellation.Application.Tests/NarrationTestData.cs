using Sonstellation.Application.Paths;
using Sonstellation.Domain.Catalog;
using Sonstellation.Domain.Common;
using Sonstellation.Domain.Paths;

namespace Sonstellation.Application.Tests;

internal static class NarrationTestData
{
    public static readonly Guid A = Guid.Parse("00000000-0000-0000-0000-00000000000a");
    public static readonly Guid B = Guid.Parse("00000000-0000-0000-0000-00000000000b");
    public static readonly Guid C = Guid.Parse("00000000-0000-0000-0000-00000000000c");

    public static Relation Rel(string record, Guid from, Guid to, RelationType type = RelationType.MemberOf, Period? period = null, string? role = null,
        SourceId source = SourceId.MusicBrainz, double confidence = 1.0, Evidence? evidence = null) =>
        new(RelationId.For(source, record, type), type, role, new EntityRef(EntityKind.Artist, from), new EntityRef(EntityKind.Artist, to),
            period ?? Period.Unknown, source, record, LicenseId.Cc0, new Confidence(confidence), new ImportRunId(Guid.Empty), evidence);

    public static Artist Artist(Guid id, string name) => new(new Mbid(id), ArtistKind.Person, name, name, null, null, Period.Unknown, [], null,
        new Prominence(0.5, "test"), new ExternalIdentifiers(null, null));

    public static readonly Relation Hop0 = Rel("r0", A, B, period: new Period(new PartialDate(1970, null, null), new PartialDate(1975, null, null), true),
        role: "bass");

    public static readonly Relation Hop1 = Rel("r1", B, C, RelationType.SideProject, source: SourceId.Derived, confidence: 0.55,
        evidence: new Evidence([Hop0.Id], "side-project", "v1"));

    public static PathResult Path() => new(new PathId("path-1"), PathOutcome.Found, [Hop0, Hop1],
        [Artist(A, "Alpha"), Artist(B, "Beta"), Artist(C, "Gamma")], 1, new DataVersion("mb-1"));
}

/// <summary>
/// D-57: the signed-in caller's own key, as the narrator and the query service see it. Like the real port it has no parameter for a user:
/// it answers for "the caller" only. <see cref="State"/> null = no signed-in caller.
/// </summary>
internal sealed class CallerKeys : Sonstellation.Application.Ports.ICallerAiKey
{
    public const string OwnKey = "sk-own-key-of-the-caller-0001";

    public Sonstellation.Domain.Personal.OwnAiKeyState? State { get; set; } = Sonstellation.Domain.Personal.OwnAiKeyState.Usable;
    public decimal Cap { get; set; } = 25m;

    /// <summary>What <c>RevealAsync</c> answers; null = the key went away between the check and the call.</summary>
    public string? Key { get; set; } = OwnKey;

    public List<Sonstellation.Domain.Personal.AiKeyBinding> Asked { get; } = [];
    public int Reveals { get; private set; }

    public Task<Sonstellation.Application.Ports.CallerAi?> GetAsync(Sonstellation.Domain.Personal.AiKeyBinding binding, CancellationToken cancellationToken)
    {
        Asked.Add(binding);
        return Task.FromResult(State is { } state ? new Sonstellation.Application.Ports.CallerAi(state, Cap) : null);
    }

    public Task<Secret?> RevealAsync(Sonstellation.Domain.Personal.AiKeyBinding binding, CancellationToken cancellationToken)
    {
        Reveals++;
        return Task.FromResult(State == Sonstellation.Domain.Personal.OwnAiKeyState.Usable && Key is not null ? Secret.Create(Key) : null);
    }
}
