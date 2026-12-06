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

internal sealed class PersonalDbContextDesignFactory : IDesignTimeDbContextFactory<PersonalDbContext>
{
    public PersonalDbContext CreateDbContext(string[] args)
    {
        var builder = new DbContextOptionsBuilder<PersonalDbContext>();
        PersonalDbContext.Configure(builder, null);
        return new PersonalDbContext(builder.Options);
    }
}
