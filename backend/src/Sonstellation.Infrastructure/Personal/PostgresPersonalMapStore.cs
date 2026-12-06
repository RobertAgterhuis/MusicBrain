using Microsoft.EntityFrameworkCore;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Common;
using Sonstellation.Domain.Personal;

namespace Sonstellation.Infrastructure.Personal;

/// <summary>FR-091 / D-38 / D-41 on PostgreSQL; every method runs in its own <see cref="PersonalSession"/> unit of work.</summary>
public sealed class PostgresPersonalMapStore(PersonalSession session) : IPersonalMapStore
{
    private const string ArtistKind = nameof(EntityKind.Artist);

    public Task<TrailHead> RecordStepAsync(
        UserId owner, EntityRef entity, string lens, int? year, DateTimeOffset now, Guid newTrailId, CancellationToken cancellationToken) =>
        session.AsOwnerAsync(owner, async (db, ct) =>
        {
            // Two tabs of one person record one after the other, so trail-session-v1 always sees the latest step.
            await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({owner.Value.ToString("D")}, 0))", ct).ConfigureAwait(false);
            var latest = await db.Trails.OrderByDescending(t => t.LastStepAt).ThenByDescending(t => t.Id).FirstOrDefaultAsync(ct).ConfigureAwait(false);
            var head = latest is null ? null : Head(latest);
            if (latest is not null && TrailRules.Continues(head, now))
            {
                latest.LastStepAt = now;
                if (!TrailRules.IsRepeat(head!, entity))
                {
                    latest.StepCount++;
                    latest.LastEntityKind = entity.Kind.ToString();
                    latest.LastEntityId = entity.Id;
                    db.TrailSteps.Add(Step(latest.Id, latest.StepCount, owner, entity, lens, year, now));
                }

                return Head(latest);
            }

            var trail = new TrailRow
            {
                Id = newTrailId,
                OwnerId = owner.Value,
                StartedAt = now,
                LastStepAt = now,
                StepCount = 1,
                LastEntityKind = entity.Kind.ToString(),
                LastEntityId = entity.Id,
            };
            db.Trails.Add(trail);
            db.TrailSteps.Add(Step(trail.Id, 1, owner, entity, lens, year, now));
            return Head(trail);
        }, cancellationToken);

    public Task<IReadOnlyList<TrailRecord>> ListTrailsAsync(UserId owner, int limit, CancellationToken cancellationToken) =>
        session.AsOwnerAsync(owner, async (db, ct) =>
        {
            var trails = await db.Trails.OrderByDescending(t => t.LastStepAt).ThenByDescending(t => t.Id).Take(limit).ToListAsync(ct).ConfigureAwait(false);
            var ids = trails.Select(t => t.Id).ToList();
            var steps = await db.TrailSteps.Where(s => ids.Contains(s.TrailId)).OrderBy(s => s.TrailId).ThenBy(s => s.Ordinal)
                .Select(s => new { s.TrailId, s.EntityKind, s.EntityId }).ToListAsync(ct).ConfigureAwait(false);
            var byTrail = steps.ToLookup(s => s.TrailId, s => Ref(s.EntityKind, s.EntityId));
            return (IReadOnlyList<TrailRecord>)[.. trails.Select(t => Record(t, byTrail[t.Id]))];
        }, cancellationToken);

    public Task<TrailRecord?> GetTrailAsync(UserId owner, Guid trailId, CancellationToken cancellationToken) =>
        session.AsOwnerAsync(owner, (db, ct) => TrailAsync(db, trailId, ct), cancellationToken);

    public Task<Guid?> KeepTrailAsync(UserId owner, Guid trailId, MapDraft draft, Guid newMapId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(draft);
        return session.AsOwnerAsync(owner, async (db, ct) =>
        {
            var trail = await db.Trails.FirstOrDefaultAsync(t => t.Id == trailId, ct).ConfigureAwait(false);
            if (trail is null) return (Guid?)null;
            if (trail.KeptMapId is { } kept) return kept;
            AddMap(db, owner, newMapId, draft, now);
            trail.KeptMapId = newMapId;
            return newMapId;
        }, cancellationToken);
    }

    public Task CreateMapAsync(UserId owner, Guid id, MapDraft draft, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(draft);
        return session.AsOwnerAsync(owner, (db, _) =>
        {
            AddMap(db, owner, id, draft, now);
            return Task.FromResult(true);
        }, cancellationToken);
    }

    public Task<IReadOnlyList<MapListItem>> ListMapsAsync(UserId owner, CancellationToken cancellationToken) =>
        session.AsOwnerAsync(owner, async (db, ct) => (IReadOnlyList<MapListItem>)await db.Maps
            .OrderByDescending(m => m.UpdatedAt).ThenBy(m => m.Id)
            .Select(m => new MapListItem(m.Id, m.Name, db.MapNodes.Count(n => n.MapId == m.Id), m.ShareToken != null, m.UpdatedAt))
            .ToListAsync(ct).ConfigureAwait(false), cancellationToken);

    public Task<MapRecord?> GetMapAsync(UserId owner, Guid id, CancellationToken cancellationToken) =>
        session.AsOwnerAsync(owner, (db, ct) => MapAsync(db, db.Maps.Where(m => m.Id == id), ct), cancellationToken);

    public Task<MapUpdateOutcome> UpdateMapAsync(
        UserId owner, Guid id, int expectedVersion, MapDraft draft, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(draft);
        return session.AsOwnerAsync(owner, async (db, ct) =>
        {
            var updated = await db.Maps.Where(m => m.Id == id && m.Version == expectedVersion).ExecuteUpdateAsync(u => u
                .SetProperty(m => m.Name, draft.Name)
                .SetProperty(m => m.Description, draft.Description)
                .SetProperty(m => m.Version, m => m.Version + 1)
                .SetProperty(m => m.UpdatedAt, now), ct).ConfigureAwait(false);
            if (updated == 0)
            {
                return await db.Maps.AnyAsync(m => m.Id == id, ct).ConfigureAwait(false) ? MapUpdateOutcome.Conflict : MapUpdateOutcome.NotFound;
            }

            await db.MapNodes.Where(n => n.MapId == id).ExecuteDeleteAsync(ct).ConfigureAwait(false);
            db.MapNodes.AddRange(Nodes(id, owner, draft.Artists));
            return MapUpdateOutcome.Updated;
        }, cancellationToken);
    }

    public Task<bool> DeleteMapAsync(UserId owner, Guid id, CancellationToken cancellationToken) =>
        session.AsOwnerAsync(owner, async (db, ct) => await db.Maps.Where(m => m.Id == id).ExecuteDeleteAsync(ct).ConfigureAwait(false) > 0,
            cancellationToken);

    public Task<bool> SetShareTokenAsync(UserId owner, Guid id, string? token, DateTimeOffset now, CancellationToken cancellationToken) =>
        session.AsOwnerAsync(owner, async (db, ct) => await db.Maps.Where(m => m.Id == id).ExecuteUpdateAsync(u => u
            .SetProperty(m => m.ShareToken, token)
            .SetProperty(m => m.SharedAt, token == null ? null : now), ct).ConfigureAwait(false) > 0, cancellationToken);

    public Task<MapRecord?> GetSharedMapAsync(string token, CancellationToken cancellationToken) =>
        session.AsShareViewerAsync(token, (db, ct) => MapAsync(db, db.Maps.Where(m => m.ShareToken == token), ct), cancellationToken);

    public Task<int> DeleteExpiredTrailsAsync(DateTimeOffset cutoff, CancellationToken cancellationToken) =>
        session.AsTrailRetentionAsync(cutoff, (db, ct) =>
            db.Trails.Where(t => t.KeptMapId == null && t.LastStepAt < cutoff).ExecuteDeleteAsync(ct), cancellationToken);

    private static void AddMap(PersonalDbContext db, UserId owner, Guid id, MapDraft draft, DateTimeOffset now)
    {
        db.Maps.Add(new MapRow
        {
            Id = id,
            OwnerId = owner.Value,
            Name = draft.Name,
            Description = draft.Description,
            Version = 1,
            CreatedAt = now,
            UpdatedAt = now,
        });
        db.MapNodes.AddRange(Nodes(id, owner, draft.Artists));
    }

    private static IEnumerable<MapNodeRow> Nodes(Guid mapId, UserId owner, IReadOnlyList<Guid> artists) =>
        artists.Select((a, i) => new MapNodeRow { MapId = mapId, Ordinal = i + 1, OwnerId = owner.Value, EntityKind = ArtistKind, EntityId = a });

    private static async Task<MapRecord?> MapAsync(PersonalDbContext db, IQueryable<MapRow> query, CancellationToken ct)
    {
        var map = await query.FirstOrDefaultAsync(ct).ConfigureAwait(false);
        if (map is null) return null;
        var artists = await db.MapNodes.Where(n => n.MapId == map.Id).OrderBy(n => n.Ordinal).Select(n => n.EntityId).ToListAsync(ct).ConfigureAwait(false);
        return new MapRecord(map.Id, new UserId(map.OwnerId), map.Name, map.Description, map.Version, map.ShareToken, artists, map.CreatedAt, map.UpdatedAt);
    }

    private static async Task<TrailRecord?> TrailAsync(PersonalDbContext db, Guid trailId, CancellationToken ct)
    {
        var trail = await db.Trails.FirstOrDefaultAsync(t => t.Id == trailId, ct).ConfigureAwait(false);
        if (trail is null) return null;
        var steps = await db.TrailSteps.Where(s => s.TrailId == trailId).OrderBy(s => s.Ordinal).Select(s => new { s.EntityKind, s.EntityId })
            .ToListAsync(ct).ConfigureAwait(false);
        return Record(trail, steps.Select(s => Ref(s.EntityKind, s.EntityId)));
    }

    private static TrailRecord Record(TrailRow t, IEnumerable<EntityRef> steps) =>
        new(t.Id, t.StartedAt, t.LastStepAt, t.StepCount, t.KeptMapId, MapRules.NodesFromTrail(steps));

    private static TrailHead Head(TrailRow t) => new(t.Id, t.LastStepAt, t.StepCount, Ref(t.LastEntityKind, t.LastEntityId), t.KeptMapId is not null);

    private static EntityRef Ref(string kind, Guid id) => new(Enum.Parse<EntityKind>(kind), id);

    private static TrailStepRow Step(Guid trailId, int ordinal, UserId owner, EntityRef entity, string lens, int? year, DateTimeOffset at) =>
        new() { TrailId = trailId, Ordinal = ordinal, OwnerId = owner.Value, EntityKind = entity.Kind.ToString(), EntityId = entity.Id, Lens = lens, Year = year, At = at };
}
