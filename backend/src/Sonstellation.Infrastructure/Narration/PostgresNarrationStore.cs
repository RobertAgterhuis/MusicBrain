using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Catalog;
using Sonstellation.Domain.Narration;
using Sonstellation.Infrastructure.Admin;

namespace Sonstellation.Infrastructure.Narration;

/// <summary>AI-05: the narration cache in <c>narration.narration_record</c>, one row per cache key (unique index; the first writer wins).</summary>
public sealed class PostgresNarrationStore(AdminDbContext db) : INarrationStore
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    public async Task<StoredNarration?> FindAsync(NarrationCacheKey key, CancellationToken cancellationToken)
    {
        var row = await db.NarrationRecords.AsNoTracking().SingleOrDefaultAsync(r => r.CacheKey == key.Value, cancellationToken)
            .ConfigureAwait(false);
        return row is null ? null : new StoredNarration(row.Id, new NarrationCacheKey(row.CacheKey), row.Kind, row.Subject, row.Provider, row.Model,
            row.PromptVersion, row.DataVersion, row.Language, row.InputHash, ReadSegments(row.Segments), row.SegmentsDropped, row.EvidenceCoverage,
            row.InputTokens, row.OutputTokens, row.LatencyMs, row.CreatedAt);
    }

    public async Task SaveAsync(StoredNarration narration, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(narration);
        db.NarrationRecords.Add(new NarrationRecordRow
        {
            Id = narration.Id,
            CacheKey = narration.Key.Value,
            Kind = narration.Kind,
            Subject = narration.Subject,
            Provider = narration.Provider,
            Model = narration.Model,
            PromptVersion = narration.PromptVersion,
            DataVersion = narration.DataVersion,
            Language = narration.Language,
            InputHash = narration.InputHash,
            Segments = WriteSegments(narration.Segments),
            SegmentsDropped = narration.SegmentsDropped,
            EvidenceCoverage = narration.EvidenceCoverage,
            InputTokens = narration.InputTokens,
            OutputTokens = narration.OutputTokens,
            LatencyMs = narration.LatencyMs,
            CreatedAt = narration.CreatedAt,
        });
        try
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Two concurrent misses narrated the same key: the stored one stays, so every later reader gets the same text (NFR-02).
        }
        finally
        {
            db.ChangeTracker.Clear();
        }
    }

    internal static string WriteSegments(IReadOnlyList<NarrationSegment> segments) => JsonSerializer.Serialize(
        segments.Select(s => new SegmentShape(s.HopIndex, s.Text, [.. s.EvidenceRelationIds.Select(r => r.Value)], s.EvidenceSnippetIds)), Options);

    internal static IReadOnlyList<NarrationSegment> ReadSegments(string json) =>
        [.. (JsonSerializer.Deserialize<List<SegmentShape>>(json, Options) ?? [])
            .Select(s => new NarrationSegment(s.HopIndex, s.Text, [.. s.EvidenceRelationIds.Select(g => new RelationId(g))], s.EvidenceSnippetIds))];

    private sealed record SegmentShape(int? HopIndex, string Text, IReadOnlyList<Guid> EvidenceRelationIds, IReadOnlyList<string>? EvidenceSnippetIds);
}
