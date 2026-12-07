using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Admin;
using Sonstellation.Domain.Narration;

namespace Sonstellation.Infrastructure.Admin;

/// <summary>FR-110: settings as one versioned JSON row; audit rows written in the same transaction as the change.</summary>
public sealed class PostgresAdminStore(AdminDbContext db) : IAdminStore
{
    public async Task<StoredSettings?> GetSettingsAsync(CancellationToken cancellationToken)
    {
        var row = await db.Settings.AsNoTracking().SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        return row is null
            ? null
            : new StoredSettings(SettingsJson.Read(row.Value), row.Version, new Actor(row.UpdatedBySubject, row.UpdatedByName), row.UpdatedAt);
    }

    public async Task<int?> SaveSettingsAsync(
        AdminSettings settings, int expectedVersion, Actor actor, DateTimeOffset at, IReadOnlyList<AuditEntry> audit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(audit);
        var row = await db.Settings.SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if ((row?.Version ?? 0) != expectedVersion) return null;
        if (row is null)
        {
            row = new AdminSettingRow { Value = "", UpdatedBySubject = actor.Subject };
            db.Settings.Add(row);
        }

        row.Value = SettingsJson.Write(settings);
        row.Version = expectedVersion + 1;
        row.UpdatedBySubject = actor.Subject;
        row.UpdatedByName = actor.Name;
        row.UpdatedAt = at;
        db.Audit.AddRange(audit.Select(AuditRows.From));
        try
        {
            // One SaveChanges = one transaction: the setting and its audit rows land together or not at all.
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return row.Version;
        }
        catch (DbUpdateConcurrencyException)
        {
            db.ChangeTracker.Clear();
            return null;
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Two first saves at once: the second loses, like any other version conflict.
            db.ChangeTracker.Clear();
            return null;
        }
    }

    public async Task<IReadOnlyList<AuditEntry>> GetAuditAsync(int limit, CancellationToken cancellationToken)
    {
        var rows = await db.Audit.AsNoTracking().OrderByDescending(a => a.At).ThenByDescending(a => a.Id).Take(limit)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return rows.Select(AuditRows.To).ToList();
    }
}

internal static class AuditRows
{
    public static AuditRow From(AuditEntry e) => new()
    {
        Id = e.Id,
        At = e.At,
        ActorSubject = e.Actor.Subject,
        ActorName = e.Actor.Name,
        Action = e.Action.ToString(),
        Target = e.Target,
        OldValue = e.OldValue,
        NewValue = e.NewValue,
    };

    public static AuditEntry To(AuditRow r) =>
        new(r.Id, r.At, new Actor(r.ActorSubject, r.ActorName), Enum.Parse<AuditAction>(r.Action), r.Target, r.OldValue, r.NewValue);
}

/// <summary>
/// The stored JSON shape of the settings, versioned by its field names; unknown providers fail loudly rather than default. Rows written before
/// the price table existed have no "prices" and read as the default table; rows without "providerDpaConfirmed" read as not confirmed; rows without "wikimediaContact" have none.
/// </summary>
internal static class SettingsJson
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    public static string Write(AdminSettings s) => JsonSerializer.Serialize(
        new Shape(s.Provider.WireName(), s.NarrationModel, s.QueryModel, s.OpenAiCompatibleBaseUrl, s.MonthlyCapEur, s.NarrationsPerUserPerDay,
            s.QueriesPerUserPerDay, [.. s.PriceTable.Select(p => new PriceShape(p.Model, p.InputEurPerMillion, p.OutputEurPerMillion))],
            s.ProviderDpaConfirmed, s.WikimediaContact), Options);

    public static AdminSettings Read(string json)
    {
        var x = JsonSerializer.Deserialize<Shape>(json, Options) ?? throw new InvalidOperationException("Stored admin settings are empty.");
        if (!AdminWireNames.TryParseProvider(x.Provider, out var provider))
        {
            throw new InvalidOperationException($"Stored admin settings name an unknown provider '{x.Provider}'.");
        }

        return new AdminSettings(provider, x.NarrationModel, x.QueryModel, x.OpenAiCompatibleBaseUrl, x.MonthlyCapEur, x.NarrationsPerUserPerDay,
            x.QueriesPerUserPerDay, x.Prices?.Select(p => new ModelPrice(p.Model, p.InputEurPerMillion, p.OutputEurPerMillion)).ToList(),
            x.ProviderDpaConfirmed ?? false, x.WikimediaContact);
    }

    private sealed record Shape(
        string Provider, string NarrationModel, string QueryModel, string? OpenAiCompatibleBaseUrl, decimal MonthlyCapEur,
        int NarrationsPerUserPerDay, int QueriesPerUserPerDay, IReadOnlyList<PriceShape>? Prices, bool? ProviderDpaConfirmed, string? WikimediaContact = null);

    private sealed record PriceShape(string Model, decimal InputEurPerMillion, decimal OutputEurPerMillion);
}
