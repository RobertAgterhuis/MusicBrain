using Sonstellation.Domain.Ops;

namespace Sonstellation.Infrastructure.Ops;

/// <summary>The lower-case names the <c>ops</c> schema stores (and the API shows) for kinds, sources and states.</summary>
public static class OpsWireNames
{
    public static string Name(this JobKind kind) => kind switch
    {
        JobKind.Download => "download",
        JobKind.Import => "import",
        JobKind.Maintenance => "maintenance",
        JobKind.UpdateCheck => "update-check",
        JobKind.Probe => "probe",
        JobKind.FirstAdmin => "first-admin",
        JobKind.InviteAccount => "invite-account",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };

    public static string Name(this DataSource source) => source switch
    {
        DataSource.MusicBrainz => "musicbrainz",
        DataSource.Wikimedia => "wikimedia",
        DataSource.Discogs => "discogs",
        _ => throw new ArgumentOutOfRangeException(nameof(source), source, null),
    };

    public static string Name(this JobState state) => state switch
    {
        JobState.Queued => "queued",
        JobState.Running => "running",
        JobState.Succeeded => "succeeded",
        JobState.Failed => "failed",
        JobState.Cancelled => "cancelled",
        _ => throw new ArgumentOutOfRangeException(nameof(state), state, null),
    };

    public static JobKind ParseKind(string name) => Enum.GetValues<JobKind>().Single(k => k.Name() == name);

    public static DataSource ParseSource(string name) => Enum.GetValues<DataSource>().Single(s => s.Name() == name);

    public static JobState ParseState(string name) => Enum.GetValues<JobState>().Single(s => s.Name() == name);
}
