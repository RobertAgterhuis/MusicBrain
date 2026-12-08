using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sonstellation.Infrastructure.Ops.Migrations;

/// <inheritdoc />
public partial class _20261208120620_InviteAccountKind : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "ck_job_kind",
            schema: "ops",
            table: "job");

        migrationBuilder.AddCheckConstraint(
            name: "ck_job_kind",
            schema: "ops",
            table: "job",
            sql: "kind in ('download', 'import', 'maintenance', 'update-check', 'probe', 'first-admin', 'invite-account')");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "ck_job_kind",
            schema: "ops",
            table: "job");

        migrationBuilder.AddCheckConstraint(
            name: "ck_job_kind",
            schema: "ops",
            table: "job",
            sql: "kind in ('download', 'import', 'maintenance', 'update-check', 'probe', 'first-admin')");
    }
}
