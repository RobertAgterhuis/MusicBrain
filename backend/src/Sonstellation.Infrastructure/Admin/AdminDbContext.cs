using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Sonstellation.Infrastructure.Admin;

/// <summary>
/// Schema <c>admin</c> (FR-110, ADR 0009): settings, encrypted external-service credentials, the audit trail and the Data Protection key ring.
/// Written by the API (unlike the catalog, which only Ingest writes); migrations are applied by <c>Sonstellation.Ingest migrate</c>.
/// </summary>
public sealed class AdminDbContext(DbContextOptions<AdminDbContext> options) : DbContext(options), IDataProtectionKeyContext
{
    public const string Schema = "admin";
    public const string MigrationsHistoryTable = "__ef_migrations_history";

    public DbSet<AdminSettingRow> Settings => Set<AdminSettingRow>();
    public DbSet<CredentialRow> Credentials => Set<CredentialRow>();
    public DbSet<AuditRow> Audit => Set<AuditRow>();
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.HasDefaultSchema(Schema);

        modelBuilder.Entity<AdminSettingRow>(e =>
        {
            e.ToTable("setting", t => t.HasCheckConstraint("ck_setting_single_row", "id = 1"));
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Value).HasColumnType("jsonb");
            e.Property(x => x.Version).IsConcurrencyToken();
        });

        modelBuilder.Entity<CredentialRow>(e =>
        {
            e.ToTable("credential");
            e.HasKey(x => x.Kind);
            e.Property(x => x.Kind).HasMaxLength(40);
            e.Property(x => x.Hint).HasMaxLength(4);
        });

        modelBuilder.Entity<AuditRow>(e =>
        {
            e.ToTable("audit");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Action).HasMaxLength(40);
            e.Property(x => x.Target).HasMaxLength(100);
            e.HasIndex(x => new { x.At, x.Id }).HasDatabaseName("ix_audit_at_id");
        });

        modelBuilder.Entity<DataProtectionKey>(e => e.ToTable("data_protection_key"));
    }
}

public sealed class AdminSettingRow
{
    public int Id { get; set; } = 1;
    public required string Value { get; set; }
    public int Version { get; set; }
    public required string UpdatedBySubject { get; set; }
    public string? UpdatedByName { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>One row per credential kind; <see cref="Ciphertext"/> is Data Protection output, never the value (ADR 0009 §3).</summary>
public sealed class CredentialRow
{
    public required string Kind { get; set; }
    public required string Ciphertext { get; set; }
    public string? Hint { get; set; }
    public required string UpdatedBySubject { get; set; }
    public string? UpdatedByName { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

public sealed class AuditRow
{
    public Guid Id { get; set; }
    public DateTimeOffset At { get; set; }
    public required string ActorSubject { get; set; }
    public string? ActorName { get; set; }
    public required string Action { get; set; }
    public required string Target { get; set; }
    public string? OldValue { get; set; }
    public string? NewValue { get; set; }
}

internal sealed class AdminDbContextDesignFactory : IDesignTimeDbContextFactory<AdminDbContext>
{
    public AdminDbContext CreateDbContext(string[] args) => new(new DbContextOptionsBuilder<AdminDbContext>()
        .UseNpgsql("Host=design-time-only", n => n.MigrationsHistoryTable(AdminDbContext.MigrationsHistoryTable, AdminDbContext.Schema))
        .UseSnakeCaseNamingConvention().Options);
}
