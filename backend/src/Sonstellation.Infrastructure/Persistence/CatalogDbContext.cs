using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Sonstellation.Infrastructure.Persistence;

/// <summary>
/// Owns the DDL of the `catalog` read model and the `ingest` bookkeeping (ADR 0002, ADR 0014). Bulk writes do not go through change
/// tracking: Ingest uses set-based SQL; this context is the single source of the schema (migrations) and of small reads.
/// </summary>
public sealed class CatalogDbContext(DbContextOptions<CatalogDbContext> options) : DbContext(options)
{
    public DbSet<ArtistRow> Artists => Set<ArtistRow>();
    public DbSet<RelationRow> Relations => Set<RelationRow>();
    public DbSet<ArtistGenreRow> ArtistGenres => Set<ArtistGenreRow>();
    public DbSet<ReleaseGroupRow> ReleaseGroups => Set<ReleaseGroupRow>();
    public DbSet<ArtistReleaseGroupRow> ArtistReleaseGroups => Set<ArtistReleaseGroupRow>();
    public DbSet<ExternalLinkRow> ExternalLinks => Set<ExternalLinkRow>();
    public DbSet<ArtistSearchTermRow> ArtistSearchTerms => Set<ArtistSearchTermRow>();
    public DbSet<DataVersionRow> DataVersions => Set<DataVersionRow>();
    public DbSet<SourceVersionRow> SourceVersions => Set<SourceVersionRow>();
    public DbSet<ArtistTextRow> ArtistTexts => Set<ArtistTextRow>();
    public DbSet<ImportRunRow> ImportRuns => Set<ImportRunRow>();
    public DbSet<ImportRunTransitionRow> ImportRunTransitions => Set<ImportRunTransitionRow>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.HasPostgresExtension("pg_trgm");
        modelBuilder.HasPostgresExtension("unaccent");
        modelBuilder.HasPostgresExtension("uuid-ossp");

        modelBuilder.Entity<ArtistRow>(e =>
        {
            e.ToTable("artist", "catalog");
            e.HasKey(x => x.Mbid);
            e.Property(x => x.CountryCode).HasMaxLength(2);
            e.Property(x => x.WikidataQid).HasMaxLength(20);
            e.HasIndex(x => x.WikidataQid);
        });

        modelBuilder.Entity<ArtistGenreRow>(e =>
        {
            e.ToTable("artist_genre", "catalog");
            e.HasKey(x => new { x.ArtistMbid, x.Genre });
        });

        modelBuilder.Entity<RelationRow>(e =>
        {
            e.ToTable("relation", "catalog");
            e.HasKey(x => x.Id);
            // Neighbourhood reads go both ways (ADR 0002): one covering index per direction.
            e.HasIndex(x => new { x.FromId, x.Type });
            e.HasIndex(x => new { x.ToId, x.Type });
            e.HasIndex(x => new { x.Source, x.SourceRecordId });
        });

        modelBuilder.Entity<ReleaseGroupRow>(e =>
        {
            e.ToTable("release_group", "catalog");
            e.HasKey(x => x.Mbid);
        });

        modelBuilder.Entity<ArtistReleaseGroupRow>(e =>
        {
            e.ToTable("artist_release_group", "catalog");
            e.HasKey(x => new { x.ArtistMbid, x.ReleaseGroupMbid });
            e.HasIndex(x => x.ReleaseGroupMbid);
            // FR-040 / NFR-01: a discography page is an index range scan, the total one probe (Various Artists: ~300 k release groups).
            e.HasIndex(x => new { x.ArtistMbid, x.Position }, "ix_artist_release_group_position").HasDatabaseName("ix_artist_release_group_position");
        });

        modelBuilder.Entity<ExternalLinkRow>(e =>
        {
            e.ToTable("external_link", "catalog");
            e.HasKey(x => new { x.SubjectId, x.Url });
        });

        modelBuilder.Entity<ArtistSearchTermRow>(e =>
        {
            e.ToTable("artist_search_term", "catalog");
            e.HasKey(x => new { x.ArtistMbid, x.Normalised });
            // Named indexes: EF treats unnamed HasIndex calls on the same column as ONE index (only the last configuration survived before).
            // ADR 0003: prefix lookups for short input (text_pattern_ops), trigram similarity for typos and longer input.
            e.HasIndex(x => x.Normalised, "ix_artist_search_term_prefix").HasDatabaseName("ix_artist_search_term_prefix").HasOperators("text_pattern_ops");
            e.HasIndex(x => x.Normalised, "ix_artist_search_term_trgm").HasDatabaseName("ix_artist_search_term_trgm").HasMethod("gin").HasOperators("gin_trgm_ops");
            // search-ranking-v2: the same two indexes over notable terms only, so common short input stays bounded (NFR-01).
            e.HasIndex(x => x.Normalised, "ix_artist_search_term_notable_prefix").HasDatabaseName("ix_artist_search_term_notable_prefix").HasOperators("text_pattern_ops").HasFilter("notable");
            e.HasIndex(x => x.Normalised, "ix_artist_search_term_notable_trgm").HasDatabaseName("ix_artist_search_term_notable_trgm").HasMethod("gin").HasOperators("gin_trgm_ops").HasFilter("notable");
        });

        modelBuilder.Entity<DataVersionRow>(e =>
        {
            e.ToTable("data_version", "catalog");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
        });

        modelBuilder.Entity<SourceVersionRow>(e =>
        {
            e.ToTable("source_version", "catalog");
            e.HasKey(x => x.Source);
        });

        modelBuilder.Entity<ArtistTextRow>(e =>
        {
            e.ToTable("artist_text", "catalog");
            e.HasKey(x => new { x.ArtistMbid, x.Language });
        });

        modelBuilder.Entity<ImportRunRow>(e =>
        {
            e.ToTable("import_run", "ingest");
            e.HasKey(x => x.Id);
            e.Property(x => x.Counts).HasColumnType("jsonb");
            e.HasIndex(x => new { x.Source, x.State });
        });

        modelBuilder.Entity<ImportRunTransitionRow>(e =>
        {
            e.ToTable("import_run_transition", "ingest");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).UseIdentityAlwaysColumn();
            e.HasIndex(x => x.ImportRunId);
        });
    }
}

/// <summary>Design-time factory for `dotnet ef migrations add` only; never used at run time and holds no credentials.</summary>
internal sealed class CatalogDbContextDesignFactory : IDesignTimeDbContextFactory<CatalogDbContext>
{
    public CatalogDbContext CreateDbContext(string[] args) => new(new DbContextOptionsBuilder<CatalogDbContext>()
        .UseNpgsql("Host=design-time-only").UseSnakeCaseNamingConvention().Options);
}
