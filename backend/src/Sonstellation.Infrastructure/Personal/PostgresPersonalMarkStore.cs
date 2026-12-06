using Microsoft.EntityFrameworkCore;
using Npgsql;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Common;
using Sonstellation.Domain.Personal;

namespace Sonstellation.Infrastructure.Personal;

/// <summary>
/// FR-093 / FR-094 on PostgreSQL: personal links, tags and favourites in <c>personal</c> (forced RLS), each call one <see cref="PersonalSession"/>
/// unit of work. Writes that check a per-user bound take a per-user advisory lock first, so two tabs cannot both pass the check.
/// </summary>
public sealed class PostgresPersonalMarkStore(PersonalSession session) : IPersonalMarkStore
{
    private const string UniqueViolation = "23505";

    public Task<IReadOnlyList<PersonalLinkRecord>> GetLinksAsync(UserId owner, Guid artist, CancellationToken cancellationToken) =>
        session.AsOwnerAsync(owner, async (db, ct) => Records(await db.PersonalLinks.AsNoTracking()
            .Where(l => l.ArtistLow == artist || l.ArtistHigh == artist).ToListAsync(ct).ConfigureAwait(false)), cancellationToken);

    public async Task<(MarkWriteOutcome Outcome, PersonalLinkRecord? Link)> CreateLinkAsync(
        UserId owner, Guid id, Guid low, Guid high, string label, DateTimeOffset now, CancellationToken cancellationToken)
    {
        try
        {
            return await session.AsOwnerAsync(owner, async (db, ct) =>
            {
                await LockAsync(db, owner, ct).ConfigureAwait(false);
                if (await db.PersonalLinks.AnyAsync(l => l.ArtistLow == low && l.ArtistHigh == high, ct).ConfigureAwait(false))
                {
                    return (MarkWriteOutcome.Duplicate, (PersonalLinkRecord?)null);
                }

                if (await db.PersonalLinks.CountAsync(ct).ConfigureAwait(false) >= PersonalLinkRules.MaxPerUser) return (MarkWriteOutcome.LimitReached, null);
                var row = new PersonalLinkRow { Id = id, OwnerId = owner.Value, ArtistLow = low, ArtistHigh = high, Label = label, CreatedAt = now, UpdatedAt = now };
                db.PersonalLinks.Add(row);
                return (MarkWriteOutcome.Done, Record(row));
            }, cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: UniqueViolation })
        {
            return (MarkWriteOutcome.Duplicate, null);
        }
    }

    public Task<MarkWriteOutcome> UpdateLinkAsync(UserId owner, Guid id, string label, DateTimeOffset now, CancellationToken cancellationToken) =>
        session.AsOwnerAsync(owner, async (db, ct) => await db.PersonalLinks.Where(l => l.Id == id)
            .ExecuteUpdateAsync(u => u.SetProperty(l => l.Label, label).SetProperty(l => l.UpdatedAt, now), ct).ConfigureAwait(false) > 0
            ? await ForgetAsync(db, ct).ConfigureAwait(false) : MarkWriteOutcome.NotFound, cancellationToken);

    public Task<MarkWriteOutcome> DeleteLinkAsync(UserId owner, Guid id, CancellationToken cancellationToken) =>
        session.AsOwnerAsync(owner, async (db, ct) => await db.PersonalLinks.Where(l => l.Id == id).ExecuteDeleteAsync(ct).ConfigureAwait(false) > 0
            ? await ForgetAsync(db, ct).ConfigureAwait(false) : MarkWriteOutcome.NotFound, cancellationToken);

    // A changed or removed label must not outlive itself in a stored personal narration (ADR 0011 §5).
    private static async Task<MarkWriteOutcome> ForgetAsync(PersonalDbContext db, CancellationToken ct)
    {
        await PostgresPersonalNarrationStore.ForgetAsync(db, ct).ConfigureAwait(false);
        return MarkWriteOutcome.Done;
    }

    public Task<IReadOnlyList<PersonalLinkRecord>> GetLinksAmongAsync(UserId owner, IReadOnlyCollection<Guid> artists, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(artists);
        var ids = artists.ToList();
        return session.AsOwnerAsync(owner, async (db, ct) => Records(await db.PersonalLinks.AsNoTracking()
            .Where(l => ids.Contains(l.ArtistLow) && ids.Contains(l.ArtistHigh)).ToListAsync(ct).ConfigureAwait(false)), cancellationToken);
    }

    public Task<IReadOnlyList<PersonalLinkRecord>> GetSharedLinksAsync(string token, CancellationToken cancellationToken) =>
        // The policy personal_link_shared_read lets a share viewer see only the map owner's links with both ends on that map.
        session.AsShareViewerAsync(token, async (db, ct) => Records(await db.PersonalLinks.AsNoTracking().ToListAsync(ct).ConfigureAwait(false)),
            cancellationToken);

    public Task<ArtistMarks> GetMarksAsync(UserId owner, Guid artist, CancellationToken cancellationToken) =>
        session.AsOwnerAsync(owner, async (db, ct) =>
            (await MarksAsync(db, [artist], ct).ConfigureAwait(false)).GetValueOrDefault(artist, new ArtistMarks(false, [])), cancellationToken);

    public Task<IReadOnlyDictionary<Guid, ArtistMarks>> GetMarksAmongAsync(UserId owner, IReadOnlyCollection<Guid> artists, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(artists);
        var ids = artists.Distinct().ToList();
        return session.AsOwnerAsync(owner, async (db, ct) => await MarksAsync(db, ids, ct).ConfigureAwait(false), cancellationToken);
    }

    public Task<MarkWriteOutcome> SetMarksAsync(
        UserId owner, Guid artist, bool favourite, IReadOnlyList<string> tags, Func<Guid> newId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tags);
        ArgumentNullException.ThrowIfNull(newId);
        var wanted = tags.ToDictionary(TagRules.Key, t => t, StringComparer.Ordinal);
        return session.AsOwnerAsync(owner, async (db, ct) =>
        {
            await LockAsync(db, owner, ct).ConfigureAwait(false);
            var isFavourite = await db.Favourites.AnyAsync(f => f.ArtistId == artist, ct).ConfigureAwait(false);
            if (favourite && !isFavourite && await db.Favourites.CountAsync(ct).ConfigureAwait(false) >= TagRules.MaxFavourites)
            {
                return MarkWriteOutcome.LimitReached;
            }

            // tag-v1: a new tagged artist counts against the per-user bound of tagged artists.
            if (wanted.Count > 0 && !await db.ArtistTags.AnyAsync(a => a.ArtistId == artist, ct).ConfigureAwait(false)
                && await db.ArtistTags.Select(a => a.ArtistId).Distinct().CountAsync(ct).ConfigureAwait(false) >= TagRules.MaxTaggedArtists)
            {
                return MarkWriteOutcome.LimitReached;
            }

            var keys = wanted.Keys.ToList();
            var existing = await db.Tags.Where(t => keys.Contains(t.Key)).ToDictionaryAsync(t => t.Key, StringComparer.Ordinal, ct).ConfigureAwait(false);
            var missing = keys.Where(k => !existing.ContainsKey(k)).ToList();
            if (missing.Count > 0 && await db.Tags.CountAsync(ct).ConfigureAwait(false) + missing.Count > TagRules.MaxPerUser)
            {
                return MarkWriteOutcome.LimitReached;
            }

            if (favourite && !isFavourite) db.Favourites.Add(new FavouriteRow { OwnerId = owner.Value, ArtistId = artist, CreatedAt = now });
            if (!favourite && isFavourite) await db.Favourites.Where(f => f.ArtistId == artist).ExecuteDeleteAsync(ct).ConfigureAwait(false);

            foreach (var key in missing)
            {
                var row = new TagRow { Id = newId(), OwnerId = owner.Value, Name = wanted[key], Key = key };
                db.Tags.Add(row);
                existing[key] = row;
            }

            var keep = existing.Values.Select(t => t.Id).ToList();
            await db.ArtistTags.Where(a => a.ArtistId == artist && !keep.Contains(a.TagId)).ExecuteDeleteAsync(ct).ConfigureAwait(false);
            var attached = await db.ArtistTags.Where(a => a.ArtistId == artist).Select(a => a.TagId).ToListAsync(ct).ConfigureAwait(false);
            foreach (var tagId in keep.Except(attached)) db.ArtistTags.Add(new ArtistTagRow { TagId = tagId, ArtistId = artist, OwnerId = owner.Value });
            await db.SaveChangesAsync(ct).ConfigureAwait(false);

            // tag-v1: a tag without artists is removed.
            await db.Tags.Where(t => !db.ArtistTags.Any(a => a.TagId == t.Id)).ExecuteDeleteAsync(ct).ConfigureAwait(false);
            return MarkWriteOutcome.Done;
        }, cancellationToken);
    }

    public Task<IReadOnlyList<TagCount>> GetTagsAsync(UserId owner, CancellationToken cancellationToken) =>
        session.AsOwnerAsync(owner, async (db, ct) => (IReadOnlyList<TagCount>)await db.Tags.AsNoTracking()
            .OrderBy(t => t.Key)
            .Select(t => new TagCount(t.Name, db.ArtistTags.Count(a => a.TagId == t.Id)))
            .ToListAsync(ct).ConfigureAwait(false), cancellationToken);

    private static async Task<IReadOnlyDictionary<Guid, ArtistMarks>> MarksAsync(PersonalDbContext db, List<Guid> artists, CancellationToken ct)
    {
        var favourites = await db.Favourites.AsNoTracking().Where(f => artists.Contains(f.ArtistId)).Select(f => f.ArtistId).ToListAsync(ct)
            .ConfigureAwait(false);
        var tags = await db.ArtistTags.AsNoTracking().Where(a => artists.Contains(a.ArtistId))
            .Join(db.Tags, a => a.TagId, t => t.Id, (a, t) => new { a.ArtistId, t.Name, t.Key })
            .ToListAsync(ct).ConfigureAwait(false);
        var byArtist = tags.GroupBy(t => t.ArtistId)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<string>)[.. g.OrderBy(t => t.Key, StringComparer.Ordinal).Select(t => t.Name)]);
        return favourites.Concat(byArtist.Keys).Distinct()
            .ToDictionary(id => id, id => new ArtistMarks(favourites.Contains(id), byArtist.GetValueOrDefault(id, [])));
    }

    private static Task<int> LockAsync(PersonalDbContext db, UserId owner, CancellationToken ct) =>
        db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({"marks:" + owner.Value.ToString("D")}, 0))", ct);

    private static IReadOnlyList<PersonalLinkRecord> Records(IEnumerable<PersonalLinkRow> rows) =>
        [.. rows.OrderBy(r => r.ArtistLow).ThenBy(r => r.ArtistHigh).Select(Record)];

    private static PersonalLinkRecord Record(PersonalLinkRow r) =>
        new(r.Id, new UserId(r.OwnerId), r.ArtistLow, r.ArtistHigh, r.Label, r.CreatedAt, r.UpdatedAt);
}
