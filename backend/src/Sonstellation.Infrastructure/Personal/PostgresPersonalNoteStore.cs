using Microsoft.EntityFrameworkCore;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Common;
using Sonstellation.Domain.Personal;

namespace Sonstellation.Infrastructure.Personal;

/// <summary>FR-092 on PostgreSQL; every method runs in its own <see cref="PersonalSession"/> unit of work (forced RLS).</summary>
public sealed class PostgresPersonalNoteStore(PersonalSession session) : IPersonalNoteStore
{
    private const string ArtistKind = nameof(EntityKind.Artist);

    public Task<NoteRecord?> GetNoteAsync(UserId owner, EntityRef target, CancellationToken cancellationToken) =>
        session.AsOwnerAsync(owner, async (db, ct) =>
        {
            var row = await Of(db, target).AsNoTracking().FirstOrDefaultAsync(ct).ConfigureAwait(false);
            return row is null ? null : Record(row);
        }, cancellationToken);

    public Task<NoteWrite> SaveNoteAsync(
        UserId owner, EntityRef target, string body, int? expectedVersion, Guid newId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        var kind = target.Kind.ToString();
        return session.AsOwnerAsync(owner, async (db, ct) =>
        {
            if (expectedVersion is null)
            {
                // Two first saves of the same note race on the unique key: the second one is a conflict, never a second note.
                var inserted = await db.Database.ExecuteSqlAsync($"""
                    INSERT INTO personal.note (id, owner_id, target_kind, target_id, body, version, created_at, updated_at)
                    VALUES ({newId}, {owner.Value}, {kind}, {target.Id}, {body}, 1, {now}, {now})
                    ON CONFLICT (owner_id, target_kind, target_id) DO NOTHING
                    """, ct).ConfigureAwait(false);
                if (inserted == 0) return new NoteWrite(NoteWriteOutcome.Conflict, null);
                db.NoteVersions.Add(new NoteVersionRow { NoteId = newId, Version = 1, OwnerId = owner.Value, Body = body, ChangedAt = now });
                return new NoteWrite(NoteWriteOutcome.Done, new NoteRecord(newId, owner, target, body, 1, now, now));
            }

            var updated = await Of(db, target).Where(n => n.Version == expectedVersion).ExecuteUpdateAsync(u => u
                .SetProperty(n => n.Body, body)
                .SetProperty(n => n.Version, n => n.Version + 1)
                .SetProperty(n => n.UpdatedAt, now), ct).ConfigureAwait(false);
            if (updated == 0)
            {
                return new NoteWrite(await Of(db, target).AnyAsync(ct).ConfigureAwait(false) ? NoteWriteOutcome.Conflict : NoteWriteOutcome.NotFound, null);
            }

            var row = await Of(db, target).AsNoTracking().FirstAsync(ct).ConfigureAwait(false);
            db.NoteVersions.Add(new NoteVersionRow { NoteId = row.Id, Version = row.Version, OwnerId = owner.Value, Body = body, ChangedAt = now });
            // note-v1 keeps the newest KeptVersions versions (this one included); older history goes in the same transaction.
            var oldest = row.Version - NoteRules.KeptVersions;
            await db.NoteVersions.Where(v => v.NoteId == row.Id && v.Version <= oldest).ExecuteDeleteAsync(ct).ConfigureAwait(false);
            await PostgresPersonalNarrationStore.ForgetAsync(db, ct).ConfigureAwait(false);
            return new NoteWrite(NoteWriteOutcome.Done, Record(row));
        }, cancellationToken);
    }

    public Task<NoteWriteOutcome> DeleteNoteAsync(UserId owner, EntityRef target, int expectedVersion, CancellationToken cancellationToken) =>
        session.AsOwnerAsync(owner, async (db, ct) =>
        {
            var deleted = await Of(db, target).Where(n => n.Version == expectedVersion).ExecuteDeleteAsync(ct).ConfigureAwait(false);
            if (deleted > 0)
            {
                await PostgresPersonalNarrationStore.ForgetAsync(db, ct).ConfigureAwait(false);
                return NoteWriteOutcome.Done;
            }

            return await Of(db, target).AnyAsync(ct).ConfigureAwait(false) ? NoteWriteOutcome.Conflict : NoteWriteOutcome.NotFound;
        }, cancellationToken);

    public Task<IReadOnlyList<NoteVersion>> GetHistoryAsync(UserId owner, EntityRef target, int limit, CancellationToken cancellationToken) =>
        session.AsOwnerAsync(owner, async (db, ct) => (IReadOnlyList<NoteVersion>)await Of(db, target)
            .Join(db.NoteVersions, n => n.Id, v => v.NoteId, (n, v) => v)
            .OrderByDescending(v => v.Version).Take(limit)
            .Select(v => new NoteVersion(v.Version, v.Body, v.ChangedAt))
            .ToListAsync(ct).ConfigureAwait(false), cancellationToken);

    public Task<IReadOnlyDictionary<Guid, string>> GetArtistNotesAsync(UserId owner, IReadOnlyCollection<Guid> artists, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(artists);
        var ids = artists.ToList();
        return session.AsOwnerAsync(owner, async (db, ct) => (IReadOnlyDictionary<Guid, string>)await db.Notes
            .Where(n => n.TargetKind == ArtistKind && ids.Contains(n.TargetId))
            .ToDictionaryAsync(n => n.TargetId, n => n.Body, ct).ConfigureAwait(false), cancellationToken);
    }

    public Task<IReadOnlyDictionary<Guid, ArtistNote>> GetArtistNoteRecordsAsync(UserId owner, IReadOnlyCollection<Guid> artists, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(artists);
        var ids = artists.ToList();
        return session.AsOwnerAsync(owner, async (db, ct) => (IReadOnlyDictionary<Guid, ArtistNote>)await db.Notes
            .Where(n => n.TargetKind == ArtistKind && ids.Contains(n.TargetId))
            .ToDictionaryAsync(n => n.TargetId, n => new ArtistNote(n.Id, n.Body, n.Version), ct).ConfigureAwait(false), cancellationToken);
    }

    public Task<IReadOnlyDictionary<Guid, string>> GetSharedArtistNotesAsync(string token, CancellationToken cancellationToken) =>
        // The policy note_shared_read lets a share viewer see only the map owner's notes on that map's artists.
        session.AsShareViewerAsync(token, async (db, ct) => (IReadOnlyDictionary<Guid, string>)await db.Notes
            .Where(n => n.TargetKind == ArtistKind)
            .ToDictionaryAsync(n => n.TargetId, n => n.Body, ct).ConfigureAwait(false), cancellationToken);

    private static IQueryable<NoteRow> Of(PersonalDbContext db, EntityRef target)
    {
        var kind = target.Kind.ToString();
        return db.Notes.Where(n => n.TargetKind == kind && n.TargetId == target.Id);
    }

    private static NoteRecord Record(NoteRow row) => new(
        row.Id, new UserId(row.OwnerId), new EntityRef(Enum.Parse<EntityKind>(row.TargetKind), row.TargetId), row.Body, row.Version, row.CreatedAt, row.UpdatedAt);
}
