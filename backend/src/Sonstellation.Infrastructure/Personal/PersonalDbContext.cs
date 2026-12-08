using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Sonstellation.Infrastructure.Personal;

/// <summary>
/// Schema <c>personal</c> (FR-090…FR-097, NFR-05, NFR-06): everything a signed-in person owns. Every table has row-level security
/// <em>forced</em> with a policy on its owner; the API reaches it only through <see cref="PersonalSession"/>, which runs each unit of work as
/// the non-login role <see cref="PersonalSession.Role"/> with the caller's id set for that transaction. Written by the API; migrations are
/// applied by <c>Sonstellation.Ingest migrate</c> (as for the admin schema).
/// </summary>
public sealed class PersonalDbContext(DbContextOptions<PersonalDbContext> options) : DbContext(options)
{
    public const string Schema = "personal";
    public const string MigrationsHistoryTable = "__ef_migrations_history";

    public DbSet<UserAccountRow> Accounts => Set<UserAccountRow>();
    public DbSet<TrailRow> Trails => Set<TrailRow>();
    public DbSet<TrailStepRow> TrailSteps => Set<TrailStepRow>();
    public DbSet<MapRow> Maps => Set<MapRow>();
    public DbSet<MapNodeRow> MapNodes => Set<MapNodeRow>();
    public DbSet<NoteRow> Notes => Set<NoteRow>();
    public DbSet<NoteVersionRow> NoteVersions => Set<NoteVersionRow>();
    public DbSet<PersonalLinkRow> PersonalLinks => Set<PersonalLinkRow>();
    public DbSet<TagRow> Tags => Set<TagRow>();
    public DbSet<ArtistTagRow> ArtistTags => Set<ArtistTagRow>();
    public DbSet<FavouriteRow> Favourites => Set<FavouriteRow>();
    public DbSet<AiConsentRow> AiConsents => Set<AiConsentRow>();
    public DbSet<PersonalNarrationRow> Narrations => Set<PersonalNarrationRow>();
    public DbSet<AiKeyRow> AiKeys => Set<AiKeyRow>();
    public DbSet<AiBudgetRow> AiBudgets => Set<AiBudgetRow>();

    /// <summary>True while <see cref="PersonalSession"/> runs a unit of work; <see cref="PersonalSessionGuard"/> refuses commands otherwise.</summary>
    internal bool InSession { get; set; }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.HasDefaultSchema(Schema);

        modelBuilder.Entity<UserAccountRow>(e =>
        {
            e.ToTable("user_account");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Issuer).HasMaxLength(Domain.Personal.OidcIdentity.MaxLength);
            e.Property(x => x.Subject).HasMaxLength(Domain.Personal.OidcIdentity.MaxLength);
            e.HasIndex(x => new { x.Issuer, x.Subject }).IsUnique().HasDatabaseName("ux_user_account_issuer_subject");
        });

        // Children carry owner_id and reference (parent id, owner id): a row can never hang under someone else's trail or map, even though
        // foreign-key checks bypass row-level security.
        modelBuilder.Entity<TrailRow>(e =>
        {
            e.ToTable("trail");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.HasAlternateKey(x => new { x.Id, x.OwnerId }).HasName("ak_trail_id_owner");
            e.Property(x => x.LastEntityKind).HasMaxLength(20);
            e.HasOne<UserAccountRow>().WithMany().HasForeignKey(x => x.OwnerId).OnDelete(DeleteBehavior.Cascade);
            // Deleting a map deletes the trail it was kept from (slice 3.2): an unkept old trail would otherwise vanish later through retention.
            e.HasOne<MapRow>().WithMany().HasForeignKey(x => x.KeptMapId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.OwnerId, x.LastStepAt }).HasDatabaseName("ix_trail_owner_last_step");
            e.HasIndex(x => x.LastStepAt).HasFilter("kept_map_id IS NULL").HasDatabaseName("ix_trail_unkept_last_step");
        });

        modelBuilder.Entity<TrailStepRow>(e =>
        {
            e.ToTable("trail_step");
            e.HasKey(x => new { x.TrailId, x.Ordinal });
            e.Property(x => x.EntityKind).HasMaxLength(20);
            e.Property(x => x.Lens).HasMaxLength(20);
            e.HasOne<TrailRow>().WithMany().HasForeignKey(x => new { x.TrailId, x.OwnerId }).HasPrincipalKey(t => new { t.Id, t.OwnerId })
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<MapRow>(e =>
        {
            e.ToTable("map");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.HasAlternateKey(x => new { x.Id, x.OwnerId }).HasName("ak_map_id_owner");
            e.Property(x => x.Name).HasMaxLength(Domain.Personal.MapRules.MaxName);
            e.Property(x => x.Description).HasMaxLength(Domain.Personal.MapRules.MaxDescription);
            e.Property(x => x.Version).IsConcurrencyToken();
            e.Property(x => x.ShareToken).HasMaxLength(22);
            e.HasIndex(x => x.ShareToken).IsUnique().HasFilter("share_token IS NOT NULL").HasDatabaseName("ux_map_share_token");
            e.HasIndex(x => new { x.OwnerId, x.UpdatedAt }).HasDatabaseName("ix_map_owner_updated");
            e.HasOne<UserAccountRow>().WithMany().HasForeignKey(x => x.OwnerId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<MapNodeRow>(e =>
        {
            e.ToTable("map_node");
            e.HasKey(x => new { x.MapId, x.Ordinal });
            e.Property(x => x.EntityKind).HasMaxLength(20);
            e.HasIndex(x => new { x.MapId, x.EntityId }).IsUnique().HasDatabaseName("ux_map_node_map_entity");
            e.HasOne<MapRow>().WithMany().HasForeignKey(x => new { x.MapId, x.OwnerId }).HasPrincipalKey(m => new { m.Id, m.OwnerId })
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<NoteRow>(e =>
        {
            e.ToTable("note");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.HasAlternateKey(x => new { x.Id, x.OwnerId }).HasName("ak_note_id_owner");
            e.Property(x => x.TargetKind).HasMaxLength(20);
            e.Property(x => x.Body).HasMaxLength(Domain.Personal.NoteRules.MaxBody);
            e.HasIndex(x => new { x.OwnerId, x.TargetKind, x.TargetId }).IsUnique().HasDatabaseName("ux_note_owner_target");
            e.HasOne<UserAccountRow>().WithMany().HasForeignKey(x => x.OwnerId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<NoteVersionRow>(e =>
        {
            e.ToTable("note_version");
            e.HasKey(x => new { x.NoteId, x.Version });
            e.Property(x => x.Body).HasMaxLength(Domain.Personal.NoteRules.MaxBody);
            e.HasOne<NoteRow>().WithMany().HasForeignKey(x => new { x.NoteId, x.OwnerId }).HasPrincipalKey(n => new { n.Id, n.OwnerId })
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<PersonalLinkRow>(e =>
        {
            e.ToTable("personal_link");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Label).HasMaxLength(Domain.Personal.PersonalLinkRules.MaxLabel);
            e.HasIndex(x => new { x.OwnerId, x.ArtistLow, x.ArtistHigh }).IsUnique().HasDatabaseName("ux_personal_link_pair");
            e.HasIndex(x => new { x.OwnerId, x.ArtistHigh }).HasDatabaseName("ix_personal_link_owner_high");
            e.HasOne<UserAccountRow>().WithMany().HasForeignKey(x => x.OwnerId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<TagRow>(e =>
        {
            e.ToTable("tag");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.HasAlternateKey(x => new { x.Id, x.OwnerId }).HasName("ak_tag_id_owner");
            e.Property(x => x.Name).HasMaxLength(Domain.Personal.TagRules.MaxName);
            e.Property(x => x.Key).HasMaxLength(Domain.Personal.TagRules.MaxName);
            e.HasIndex(x => new { x.OwnerId, x.Key }).IsUnique().HasDatabaseName("ux_tag_owner_key");
            e.HasOne<UserAccountRow>().WithMany().HasForeignKey(x => x.OwnerId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ArtistTagRow>(e =>
        {
            e.ToTable("artist_tag");
            e.HasKey(x => new { x.TagId, x.ArtistId });
            e.HasIndex(x => new { x.OwnerId, x.ArtistId }).HasDatabaseName("ix_artist_tag_owner_artist");
            e.HasOne<TagRow>().WithMany().HasForeignKey(x => new { x.TagId, x.OwnerId }).HasPrincipalKey(t => new { t.Id, t.OwnerId })
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<FavouriteRow>(e =>
        {
            e.ToTable("favourite");
            e.HasKey(x => new { x.OwnerId, x.ArtistId });
            e.HasOne<UserAccountRow>().WithMany().HasForeignKey(x => x.OwnerId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<AiConsentRow>(e =>
        {
            e.ToTable("ai_consent", t => t.HasCheckConstraint("ck_ai_consent_scope", "scope IN ('notes', 'personalLinks')"));
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Scope).HasMaxLength(20);
            e.HasIndex(x => new { x.OwnerId, x.Scope }).IsUnique().HasFilter("revoked_at IS NULL").HasDatabaseName("ux_ai_consent_active");
            e.HasIndex(x => new { x.OwnerId, x.Scope, x.GrantedAt }).HasDatabaseName("ix_ai_consent_owner_scope_granted");
            e.HasOne<UserAccountRow>().WithMany().HasForeignKey(x => x.OwnerId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<PersonalNarrationRow>(e =>
        {
            e.ToTable("narration");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.CacheKey).HasMaxLength(64);
            e.HasIndex(x => new { x.OwnerId, x.CacheKey }).IsUnique().HasDatabaseName("ux_narration_owner_cache_key");
            e.Property(x => x.Kind).HasMaxLength(20);
            e.Property(x => x.Subject).HasMaxLength(100);
            e.Property(x => x.Provider).HasMaxLength(40);
            e.Property(x => x.Model).HasMaxLength(100);
            e.Property(x => x.PromptVersion).HasMaxLength(40);
            e.Property(x => x.DataVersion).HasMaxLength(100);
            e.Property(x => x.Language).HasMaxLength(10);
            e.Property(x => x.InputHash).HasMaxLength(64);
            e.Property(x => x.Segments).HasColumnType("jsonb");
            e.HasOne<UserAccountRow>().WithMany().HasForeignKey(x => x.OwnerId).OnDelete(DeleteBehavior.Cascade);
        });

        // D-57: at most one key per owner (the owner is the primary key); it goes with the account.
        modelBuilder.Entity<AiKeyRow>(e =>
        {
            e.ToTable("ai_key", t => t.HasCheckConstraint("ck_ai_key_filled", "provider <> '' AND ciphertext <> ''"));
            e.HasKey(x => x.OwnerId);
            e.Property(x => x.OwnerId).ValueGeneratedNever();
            e.Property(x => x.Provider).HasMaxLength(40);
            e.Property(x => x.Endpoint).HasMaxLength(500);
            e.Property(x => x.Hint).HasMaxLength(4);
            e.HasOne<UserAccountRow>().WithMany().HasForeignKey(x => x.OwnerId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<AiBudgetRow>(e =>
        {
            e.ToTable("ai_budget", t => t.HasCheckConstraint("ck_ai_budget_cap", "monthly_cap_eur >= 0 AND monthly_cap_eur <= 1000"));
            e.HasKey(x => x.OwnerId);
            e.Property(x => x.OwnerId).ValueGeneratedNever();
            e.Property(x => x.MonthlyCapEur).HasPrecision(6, 2);
            e.HasOne<UserAccountRow>().WithMany().HasForeignKey(x => x.OwnerId).OnDelete(DeleteBehavior.Cascade);
        });
    }

    internal static void Configure(DbContextOptionsBuilder builder, Npgsql.NpgsqlDataSource? dataSource) =>
        (dataSource is null ? builder.UseNpgsql("Host=design-time-only", History) : builder.UseNpgsql(dataSource, History)).UseSnakeCaseNamingConvention();

    private static void History(Npgsql.EntityFrameworkCore.PostgreSQL.Infrastructure.NpgsqlDbContextOptionsBuilder n) =>
        n.MigrationsHistoryTable(MigrationsHistoryTable, Schema);
}

/// <summary>FR-090: a person known by OIDC issuer and subject only (NFR-06: no name, no e-mail).</summary>
public sealed class UserAccountRow
{
    public Guid Id { get; set; }
    public required string Issuer { get; set; }
    public required string Subject { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>FR-091: a trail; the last entity is kept on the row so trail-session-v1 can tell a repeat without reading the steps.</summary>
public sealed class TrailRow
{
    public Guid Id { get; set; }
    public Guid OwnerId { get; set; }
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset LastStepAt { get; set; }
    public int StepCount { get; set; }
    public required string LastEntityKind { get; set; }
    public Guid LastEntityId { get; set; }
    public Guid? KeptMapId { get; set; }
}

public sealed class TrailStepRow
{
    public Guid TrailId { get; set; }
    public int Ordinal { get; set; }
    public Guid OwnerId { get; set; }
    public required string EntityKind { get; set; }
    public Guid EntityId { get; set; }
    public required string Lens { get; set; }
    public int? Year { get; set; }
    public DateTimeOffset At { get; set; }
}

/// <summary>FR-091 / D-41: a map; <see cref="ShareToken"/> is the secret of its read-only link (null: private).</summary>
public sealed class MapRow
{
    public Guid Id { get; set; }
    public Guid OwnerId { get; set; }
    public required string Name { get; set; }
    public string? Description { get; set; }
    public int Version { get; set; }
    public string? ShareToken { get; set; }
    public DateTimeOffset? SharedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

public sealed class MapNodeRow
{
    public Guid MapId { get; set; }
    public int Ordinal { get; set; }
    public Guid OwnerId { get; set; }
    public required string EntityKind { get; set; }
    public Guid EntityId { get; set; }
}

internal sealed class PersonalDbContextDesignFactory : IDesignTimeDbContextFactory<PersonalDbContext>
{
    public PersonalDbContext CreateDbContext(string[] args)
    {
        var builder = new DbContextOptionsBuilder<PersonalDbContext>();
        PersonalDbContext.Configure(builder, null);
        return new PersonalDbContext(builder.Options);
    }
}

/// <summary>FR-092: one note per owner and target (rule note-v1); <see cref="Version"/> counts saves from 1.</summary>
public sealed class NoteRow
{
    public Guid Id { get; set; }
    public Guid OwnerId { get; set; }
    public required string TargetKind { get; set; }
    public Guid TargetId { get; set; }
    public required string Body { get; set; }
    public int Version { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>FR-092: the text of every saved version (history); deleted with the note.</summary>
public sealed class NoteVersionRow
{
    public Guid NoteId { get; set; }
    public int Version { get; set; }
    public Guid OwnerId { get; set; }
    public required string Body { get; set; }
    public DateTimeOffset ChangedAt { get; set; }
}

/// <summary>FR-093: a personal link (personal-link-v1) — its own table in <c>personal</c>, never in <c>catalog</c>.</summary>
public sealed class PersonalLinkRow
{
    public Guid Id { get; set; }
    public Guid OwnerId { get; set; }
    public Guid ArtistLow { get; set; }
    public Guid ArtistHigh { get; set; }
    public string Label { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>FR-094: an owner's tag (tag-v1); <see cref="Key"/> is the case-insensitive identity.</summary>
public sealed class TagRow
{
    public Guid Id { get; set; }
    public Guid OwnerId { get; set; }
    public string Name { get; set; } = "";
    public string Key { get; set; } = "";
}

public sealed class ArtistTagRow
{
    public Guid TagId { get; set; }
    public Guid ArtistId { get; set; }
    public Guid OwnerId { get; set; }
}

public sealed class FavouriteRow
{
    public Guid OwnerId { get; set; }
    public Guid ArtistId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>FR-111: one grant of AI consent for a scope; <see cref="RevokedAt"/> stamps its withdrawal. At most one active row per scope.</summary>
public sealed class AiConsentRow
{
    public Guid Id { get; set; }
    public Guid OwnerId { get; set; }
    public string Scope { get; set; } = "";
    public DateTimeOffset GrantedAt { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
}

/// <summary>ADR 0011 §5: a narration that included the owner's personal data; deleted on revocation and with the account.</summary>
public sealed class PersonalNarrationRow
{
    public Guid Id { get; set; }
    public Guid OwnerId { get; set; }
    public string CacheKey { get; set; } = "";
    public string Kind { get; set; } = "";
    public string Subject { get; set; } = "";
    public string Provider { get; set; } = "";
    public string Model { get; set; } = "";
    public string PromptVersion { get; set; } = "";
    public string DataVersion { get; set; } = "";
    public string Language { get; set; } = "";
    public string InputHash { get; set; } = "";
    public string Segments { get; set; } = "[]";
    public int SegmentsDropped { get; set; }
    public double EvidenceCoverage { get; set; }
    public long InputTokens { get; set; }
    public long OutputTokens { get; set; }
    public long LatencyMs { get; set; }
    public Guid[] ConsentIds { get; set; } = [];
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>
/// D-57: a user's own AI key, encrypted with Data Protection for this owner and this provider endpoint (<see cref="OwnAiKeyCipher"/>).
/// <see cref="Provider"/> and <see cref="Endpoint"/> say where it was entered for (rule own-ai-key-v1). Never exported, never returned.
/// </summary>
public sealed class AiKeyRow
{
    public Guid OwnerId { get; set; }
    public string Provider { get; set; } = "";
    public string Endpoint { get; set; } = "";
    public string Ciphertext { get; set; } = "";
    public string? Hint { get; set; }
    public DateTimeOffset SetAt { get; set; }
}

/// <summary>D-57: the monthly cap a user chose for their own AI use; no row means the default.</summary>
public sealed class AiBudgetRow
{
    public Guid OwnerId { get; set; }
    public decimal MonthlyCapEur { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}
