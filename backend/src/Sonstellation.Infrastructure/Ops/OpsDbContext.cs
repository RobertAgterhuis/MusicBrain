using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Sonstellation.Infrastructure.Ops;

/// <summary>
/// Schema <c>ops</c> (D-50, ADR 0018 §2): the worker's job queue, the job logs and the installation row. A context of its own (with its own
/// migration history) because neither the API's admin schema nor the ingest-owned catalog owns it: the API enqueues and reads, the worker
/// moves the jobs. Migrations are applied by <c>Sonstellation.Ingest migrate</c> (and by the worker at start). Reads and writes go through
/// <see cref="PostgresJobQueue"/> in SQL; the context exists for the schema.
/// </summary>
public sealed class OpsDbContext(DbContextOptions<OpsDbContext> options) : DbContext(options)
{
    public const string Schema = "ops";
    public const string MigrationsHistoryTable = "__ef_migrations_history";

    public DbSet<JobRow> Jobs => Set<JobRow>();
    public DbSet<JobLogRow> JobLog => Set<JobLogRow>();
    public DbSet<InstallationRow> Installation => Set<InstallationRow>();
    public DbSet<ScheduleRow> Schedules => Set<ScheduleRow>();
    public DbSet<SourceStatusRow> SourceStatus => Set<SourceStatusRow>();
    public DbSet<DiskProbeRow> DiskProbe => Set<DiskProbeRow>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.HasDefaultSchema(Schema);

        modelBuilder.Entity<JobRow>(e =>
        {
            e.ToTable("job", t =>
            {
                t.HasCheckConstraint("ck_job_state", "state in ('queued', 'running', 'succeeded', 'failed', 'cancelled')");
                t.HasCheckConstraint("ck_job_kind", "kind in ('download', 'import', 'maintenance', 'update-check', 'probe', 'first-admin', 'invite-account')");
                t.HasCheckConstraint("ck_job_source", "source is null or source in ('musicbrainz', 'wikimedia', 'discogs')");
                t.HasCheckConstraint("ck_job_progress", "bytes_done >= 0 and (bytes_total is null or bytes_total >= 0) and rows >= 0 and attempt >= 0");
            });
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Kind).HasMaxLength(20);
            e.Property(x => x.Source).HasMaxLength(20);
            e.Property(x => x.State).HasMaxLength(10);
            e.Property(x => x.Step).HasMaxLength(100);
            e.Property(x => x.CompletedSteps).HasColumnType("text[]");
            e.Property(x => x.RequestedBy).HasMaxLength(255);
            e.Property(x => x.LeaseOwner).HasMaxLength(100);
            e.Property(x => x.ErrorCode).HasMaxLength(40);
            e.Property(x => x.Payload).HasColumnType("jsonb");
            e.Property(x => x.Result).HasColumnType("jsonb");
            e.HasIndex(x => new { x.ChainId, x.ChainOrder }).IsUnique().HasDatabaseName("ux_job_chain_order");
            e.HasIndex(x => new { x.State, x.CreatedAt }).HasDatabaseName("ix_job_state_created");
        });

        modelBuilder.Entity<JobLogRow>(e =>
        {
            e.ToTable("job_log", t => t.HasCheckConstraint("ck_job_log_level", "level in ('info', 'warning', 'error')"));
            e.HasKey(x => x.Sequence);
            e.Property(x => x.Sequence).UseIdentityAlwaysColumn();
            e.Property(x => x.Level).HasMaxLength(10);
            e.Property(x => x.Message).HasMaxLength(JobLogText.MaxLength);
            e.HasIndex(x => new { x.JobId, x.Sequence }).HasDatabaseName("ix_job_log_job_sequence");
            e.HasOne<JobRow>().WithMany().HasForeignKey(x => x.JobId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ScheduleRow>(e =>
        {
            e.ToTable("schedule");
            e.HasKey(x => x.Name);
            e.Property(x => x.Name).HasMaxLength(40);
        });

        modelBuilder.Entity<SourceStatusRow>(e =>
        {
            e.ToTable("source_status", t =>
            {
                t.HasCheckConstraint("ck_source_status_source", "source in ('musicbrainz', 'discogs')");
                t.HasCheckConstraint("ck_source_status_bytes", "available_bytes is null or available_bytes >= 0");
            });
            e.HasKey(x => x.Source);
            e.Property(x => x.Source).HasMaxLength(20);
            e.Property(x => x.AvailableVersion).HasMaxLength(40);
            e.Property(x => x.ErrorCode).HasMaxLength(40);
        });

        modelBuilder.Entity<DiskProbeRow>(e =>
        {
            e.ToTable("disk_probe", t =>
            {
                t.HasCheckConstraint("ck_disk_probe_single_row", "id = 1");
                t.HasCheckConstraint("ck_disk_probe_bytes",
                    "data_free_bytes >= 0 and (data_total_bytes is null or data_total_bytes >= 0) and (database_free_bytes is null or database_free_bytes >= 0) and (database_total_bytes is null or database_total_bytes >= 0)");
            });
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.WorkerId).HasMaxLength(100);
        });

        modelBuilder.Entity<InstallationRow>(e =>
        {
            e.ToTable("installation", t =>
            {
                t.HasCheckConstraint("ck_installation_single_row", "id = 1");
                t.HasCheckConstraint("ck_installation_phase", "phase in ('not_started', 'in_progress', 'completed')");
                t.HasCheckConstraint("ck_installation_completed", "(phase = 'completed') = (completed_at is not null)");
            });
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Phase).HasMaxLength(20);
        });
    }
}

/// <summary>A row of <c>ops.job</c>; wire names are lower case (<c>download</c>, <c>musicbrainz</c>, <c>running</c>).</summary>
public sealed class JobRow
{
    public Guid Id { get; set; }
    public Guid ChainId { get; set; }
    public int ChainOrder { get; set; }
    public required string Kind { get; set; }
    public string? Source { get; set; }
    public required string State { get; set; }
    public string? Step { get; set; }
    public List<string> CompletedSteps { get; set; } = [];
    public long BytesDone { get; set; }
    public long? BytesTotal { get; set; }
    public long Rows { get; set; }
    public int Attempt { get; set; }
    public string? ErrorCode { get; set; }
    public required string RequestedBy { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? StartedAt { get; set; }
    public DateTimeOffset? FinishedAt { get; set; }
    public string? LeaseOwner { get; set; }
    public DateTimeOffset? LeaseUntil { get; set; }
    public DateTimeOffset? CancelRequestedAt { get; set; }
    public required string Payload { get; set; }

    /// <summary>Data Protection output (ADR 0018 §5); wiped when the job finishes.</summary>
    public byte[]? EncryptedPayload { get; set; }

    public string? Result { get; set; }
}

public sealed class JobLogRow
{
    public long Sequence { get; set; }
    public Guid JobId { get; set; }
    public DateTimeOffset At { get; set; }
    public required string Level { get; set; }
    public required string Message { get; set; }
}

/// <summary>A row of <c>ops.schedule</c> (rule update-check-schedule-v1): when a scheduled job is due next.</summary>
public sealed class ScheduleRow
{
    public required string Name { get; set; }
    public DateTimeOffset NextRunAt { get; set; }
    public DateTimeOffset? LastRunAt { get; set; }
}

/// <summary>A row of <c>ops.source_status</c>: the newest published release of a source as the last update check saw it (slice 4.3).</summary>
public sealed class SourceStatusRow
{
    public required string Source { get; set; }
    public string? AvailableVersion { get; set; }
    public long? AvailableBytes { get; set; }
    public DateTimeOffset? AvailableSeenAt { get; set; }
    public DateTimeOffset CheckedAt { get; set; }
    public string? ErrorCode { get; set; }
}

/// <summary>The one row of <c>ops.disk_probe</c>: the worker's last look at its disks (slices 4.3, 4.4).</summary>
public sealed class DiskProbeRow
{
    public int Id { get; set; } = 1;
    public DateTimeOffset ProbedAt { get; set; }
    public required string WorkerId { get; set; }
    public long DataFreeBytes { get; set; }
    public long? DataTotalBytes { get; set; }
    public long? DatabaseFreeBytes { get; set; }
    public long? DatabaseTotalBytes { get; set; }
    public bool Shared { get; set; }
    public bool VirtualDisk { get; set; }
}

public sealed class InstallationRow
{
    public int Id { get; set; } = 1;
    public required string Phase { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }

    /// <summary>Rule installation-v2: completed without setup because the catalogue was already imported (an installation from before 4.2).</summary>
    public bool Adopted { get; set; }

    /// <summary>Rule first-admin-run-v1: when the first administrator's account was ready; set once by the worker, never changed (trigger).</summary>
    public DateTimeOffset? AdminCreatedAt { get; set; }
}

internal sealed class OpsDbContextDesignFactory : IDesignTimeDbContextFactory<OpsDbContext>
{
    public OpsDbContext CreateDbContext(string[] args) => new(new DbContextOptionsBuilder<OpsDbContext>()
        .UseNpgsql("Host=design-time-only", n => n.MigrationsHistoryTable(OpsDbContext.MigrationsHistoryTable, OpsDbContext.Schema))
        .UseSnakeCaseNamingConvention().Options);
}
