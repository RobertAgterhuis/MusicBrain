using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Sonstellation.Infrastructure.Admin;

/// <summary>
/// Schema <c>admin</c> (FR-110, ADR 0009): settings, encrypted external-service credentials, the audit trail, the Data Protection key ring and
/// the AI usage ledger (NFR-08). The narration cache (AI-05) lives in schema <c>narration</c> but shares this context and its migrations: both
/// are written by the API at run time, and one migration history keeps their deployment in step.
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
    public DbSet<AiUsageRow> AiUsage => Set<AiUsageRow>();
    public DbSet<NarrationRecordRow> NarrationRecords => Set<NarrationRecordRow>();
    public DbSet<AccountDeletionRow> AccountDeletions => Set<AccountDeletionRow>();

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

        modelBuilder.Entity<AiUsageRow>(e =>
        {
            e.ToTable("ai_usage", t => t.HasCheckConstraint("ck_ai_usage_status", "status in ('reserved', 'settled', 'released')"));
            e.HasKey(x => x.RequestId);
            e.Property(x => x.RequestId).ValueGeneratedNever();
            e.Property(x => x.Bucket).HasMaxLength(100);
            e.Property(x => x.Kind).HasMaxLength(20);
            e.Property(x => x.Model).HasMaxLength(100);
            e.Property(x => x.Status).HasMaxLength(10);
            e.Property(x => x.ReservedEur).HasPrecision(12, 4);
            e.Property(x => x.CostEur).HasPrecision(12, 4);
            e.HasIndex(x => new { x.Bucket, x.Day, x.Kind }).HasDatabaseName("ix_ai_usage_bucket_day_kind");
            // D-57: the cap is each caller's own, so a month is always read for one bucket.
            e.HasIndex(x => new { x.Bucket, x.Month }).HasDatabaseName("ix_ai_usage_bucket_month");
        });

        modelBuilder.Entity<AccountDeletionRow>(e =>
        {
            e.ToTable("account_deletion");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Issuer).HasMaxLength(255);
            e.Property(x => x.Subject).HasMaxLength(255);
            e.Property(x => x.UsageBucket).HasMaxLength(100);
            e.HasIndex(x => new { x.Issuer, x.Subject }).IsUnique().HasDatabaseName("ux_account_deletion_identity");
        });

        modelBuilder.Entity<NarrationRecordRow>(e =>
        {
            e.ToTable("narration_record", NarrationSchema);
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.CacheKey).HasMaxLength(64);
            e.HasIndex(x => x.CacheKey).IsUnique().HasDatabaseName("ux_narration_record_cache_key");
            e.Property(x => x.Kind).HasMaxLength(20);
            e.Property(x => x.Subject).HasMaxLength(100);
            e.Property(x => x.Provider).HasMaxLength(40);
            e.Property(x => x.Model).HasMaxLength(100);
            e.Property(x => x.PromptVersion).HasMaxLength(40);
            e.Property(x => x.DataVersion).HasMaxLength(100);
            e.Property(x => x.Language).HasMaxLength(10);
            e.Property(x => x.InputHash).HasMaxLength(64);
            e.Property(x => x.Segments).HasColumnType("jsonb");
        });

        // Slice 4.9 (D-60, ADR 0021): the user list. Its own schema, this context's migrations: a change of the list and its audit row are
        // one transaction. Read and written with plain SQL by PostgresAccessStore; the model is here for the migrations.
        modelBuilder.Entity<UserEntryRow>(e =>
        {
            e.ToTable("user_entry", AccessSchema, t =>
            {
                t.HasCheckConstraint("ck_user_entry_status", "status in ('invited', 'active', 'disabled')");
                t.HasCheckConstraint("ck_user_entry_role", "role in ('user', 'data-manager', 'administrator')");
                t.HasCheckConstraint("ck_user_entry_account", "account in ('none', 'pending', 'created', 'linked', 'failed')");
                // An invitation is nobody's yet (no issuer); anything else belongs to one sign-in identity.
                t.HasCheckConstraint("ck_user_entry_identity",
                    "(status = 'invited' and issuer is null) or (status <> 'invited' and issuer is not null and subject is not null)");
                t.HasCheckConstraint("ck_user_entry_not_blank", "email <> '' and issuer <> '' and subject <> ''");
                t.HasCheckConstraint("ck_user_entry_email_normalised", "email = lower(btrim(email))");
            });
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Email).HasMaxLength(254);
            e.Property(x => x.Status).HasMaxLength(10);
            e.Property(x => x.Role).HasMaxLength(20);
            e.Property(x => x.Issuer).HasMaxLength(255);
            e.Property(x => x.Subject).HasMaxLength(255);
            e.Property(x => x.Account).HasMaxLength(10);
            e.Property(x => x.AccountError).HasMaxLength(60);
            e.Property(x => x.InvitedBy).HasMaxLength(200);
            e.HasIndex(x => x.Email).IsUnique().HasFilter("email is not null").HasDatabaseName("ux_user_entry_email");
            // One entry per sign-in identity once bound; one invitation per account the worker made.
            e.HasIndex(x => new { x.Issuer, x.Subject }).IsUnique().HasFilter("issuer is not null").HasDatabaseName("ux_user_entry_identity");
            e.HasIndex(x => x.Subject).IsUnique().HasFilter("issuer is null and subject is not null").HasDatabaseName("ux_user_entry_invited_subject");
        });
    }

    public const string NarrationSchema = "narration";
    public const string AccessSchema = "access";
}

/// <summary>
/// One entry of the user list (D-60). <see cref="Email"/> is the normalised invited address, null for an account adopted from before the list;
/// <see cref="Issuer"/> is set at the first sign-in and never changes afterwards (trigger <c>access.user_entry_guard</c>).
/// </summary>
public sealed class UserEntryRow
{
    public Guid Id { get; set; }
    public string? Email { get; set; }
    public required string Status { get; set; }
    public required string Role { get; set; }
    public string? Issuer { get; set; }
    public string? Subject { get; set; }
    public required string Account { get; set; }
    public string? AccountError { get; set; }
    public string? InvitedBy { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? ActivatedAt { get; set; }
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

/// <summary>
/// NFR-08 ledger row (ADR 0007 §7): one model call, reserved before and settled after. <see cref="Bucket"/> is the signed-in caller
/// (<c>user:</c> + token subject; D-57: no model is called for anyone else) or <c>deleted</c> after their account went (NFR-06); rows from
/// before D-57 may carry <c>anon:</c> + a keyed hash whose key no longer exists. <see cref="Month"/> is "yyyy-MM" (UTC) for the caller's own cap.
/// </summary>
public sealed class AiUsageRow
{
    public Guid RequestId { get; set; }
    public required string Bucket { get; set; }
    public DateOnly Day { get; set; }
    public required string Month { get; set; }
    public required string Kind { get; set; }
    public required string Model { get; set; }
    public required string Status { get; set; }
    public decimal ReservedEur { get; set; }
    public decimal? CostEur { get; set; }
    public long? InputTokens { get; set; }
    public long? OutputTokens { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? SettledAt { get; set; }
}

/// <summary>AI-05 / AI-08: a stored narration. <see cref="Segments"/> is the validated segments as JSON; the prompt text is never stored.</summary>
public sealed class NarrationRecordRow
{
    public Guid Id { get; set; }
    public required string CacheKey { get; set; }
    public required string Kind { get; set; }
    public required string Subject { get; set; }
    public required string Provider { get; set; }
    public required string Model { get; set; }
    public required string PromptVersion { get; set; }
    public required string DataVersion { get; set; }
    public required string Language { get; set; }
    public required string InputHash { get; set; }
    public required string Segments { get; set; }
    public int SegmentsDropped { get; set; }
    public double EvidenceCoverage { get; set; }
    public long InputTokens { get; set; }
    public long OutputTokens { get; set; }
    public long LatencyMs { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

internal sealed class AdminDbContextDesignFactory : IDesignTimeDbContextFactory<AdminDbContext>
{
    public AdminDbContext CreateDbContext(string[] args) => new(new DbContextOptionsBuilder<AdminDbContext>()
        .UseNpgsql("Host=design-time-only", n => n.MigrationsHistoryTable(AdminDbContext.MigrationsHistoryTable, AdminDbContext.Schema))
        .UseSnakeCaseNamingConvention().Options);
}

/// <summary>NFR-06 / D-42: a deleted user whose sign-in account an administrator still removes by hand; the row goes when that is done.</summary>
public sealed class AccountDeletionRow
{
    public Guid Id { get; set; }
    public required string Issuer { get; set; }
    public required string Subject { get; set; }

    /// <summary>The user's AI usage bucket; renamed to <c>deleted</c> only on resolve, so the daily quota holds while the sign-in still works.</summary>
    public required string UsageBucket { get; set; }

    public DateTimeOffset DeletedAt { get; set; }
}
