using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sonstellation.Infrastructure.Admin.Migrations;

/// <inheritdoc />
public partial class _20261206121528_AccountDeletionQueue : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "account_deletion",
            schema: "admin",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                issuer = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                subject = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                usage_bucket = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                deleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_account_deletion", x => x.id);
            });

        migrationBuilder.CreateIndex(
            name: "ux_account_deletion_identity",
            schema: "admin",
            table: "account_deletion",
            columns: new[] { "issuer", "subject" },
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "account_deletion",
            schema: "admin");
    }
}
