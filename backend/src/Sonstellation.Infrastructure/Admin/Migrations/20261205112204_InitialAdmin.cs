using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Sonstellation.Infrastructure.Admin.Migrations;

/// <inheritdoc />
public partial class InitialAdmin : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(
            name: "admin");

        migrationBuilder.CreateTable(
            name: "audit",
            schema: "admin",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                actor_subject = table.Column<string>(type: "text", nullable: false),
                actor_name = table.Column<string>(type: "text", nullable: true),
                action = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                target = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                old_value = table.Column<string>(type: "text", nullable: true),
                new_value = table.Column<string>(type: "text", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_audit", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "credential",
            schema: "admin",
            columns: table => new
            {
                kind = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                ciphertext = table.Column<string>(type: "text", nullable: false),
                hint = table.Column<string>(type: "character varying(4)", maxLength: 4, nullable: true),
                updated_by_subject = table.Column<string>(type: "text", nullable: false),
                updated_by_name = table.Column<string>(type: "text", nullable: true),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_credential", x => x.kind);
            });

        migrationBuilder.CreateTable(
            name: "data_protection_key",
            schema: "admin",
            columns: table => new
            {
                id = table.Column<int>(type: "integer", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                friendly_name = table.Column<string>(type: "text", nullable: true),
                xml = table.Column<string>(type: "text", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_data_protection_key", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "setting",
            schema: "admin",
            columns: table => new
            {
                id = table.Column<int>(type: "integer", nullable: false),
                value = table.Column<string>(type: "jsonb", nullable: false),
                version = table.Column<int>(type: "integer", nullable: false),
                updated_by_subject = table.Column<string>(type: "text", nullable: false),
                updated_by_name = table.Column<string>(type: "text", nullable: true),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_setting", x => x.id);
                table.CheckConstraint("ck_setting_single_row", "id = 1");
            });

        migrationBuilder.CreateIndex(
            name: "ix_audit_at_id",
            schema: "admin",
            table: "audit",
            columns: new[] { "at", "id" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "audit",
            schema: "admin");

        migrationBuilder.DropTable(
            name: "credential",
            schema: "admin");

        migrationBuilder.DropTable(
            name: "data_protection_key",
            schema: "admin");

        migrationBuilder.DropTable(
            name: "setting",
            schema: "admin");
    }
}
