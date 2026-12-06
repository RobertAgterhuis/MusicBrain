using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sonstellation.Infrastructure.Personal.Migrations;

/// <inheritdoc />
public partial class _20261206102707_Notes : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "note",
            schema: "personal",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                owner_id = table.Column<Guid>(type: "uuid", nullable: false),
                target_kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                target_id = table.Column<Guid>(type: "uuid", nullable: false),
                body = table.Column<string>(type: "character varying(10000)", maxLength: 10000, nullable: false),
                version = table.Column<int>(type: "integer", nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_note", x => x.id);
                table.UniqueConstraint("ak_note_id_owner", x => new { x.id, x.owner_id });
                table.ForeignKey(
                    name: "fk_note_user_account_owner_id",
                    column: x => x.owner_id,
                    principalSchema: "personal",
                    principalTable: "user_account",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "note_version",
            schema: "personal",
            columns: table => new
            {
                note_id = table.Column<Guid>(type: "uuid", nullable: false),
                version = table.Column<int>(type: "integer", nullable: false),
                owner_id = table.Column<Guid>(type: "uuid", nullable: false),
                body = table.Column<string>(type: "character varying(10000)", maxLength: 10000, nullable: false),
                changed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_note_version", x => new { x.note_id, x.version });
                table.ForeignKey(
                    name: "fk_note_version_note_note_id_owner_id",
                    columns: x => new { x.note_id, x.owner_id },
                    principalSchema: "personal",
                    principalTable: "note",
                    principalColumns: new[] { "id", "owner_id" },
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "ux_note_owner_target",
            schema: "personal",
            table: "note",
            columns: new[] { "owner_id", "target_kind", "target_id" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_note_version_note_id_owner_id",
            schema: "personal",
            table: "note_version",
            columns: new[] { "note_id", "owner_id" });

        // FR-092 / NFR-05: owner policies (forced RLS), and D-41: a share viewer reads the map owner's notes on that map's artists only.
        migrationBuilder.Sql("""
            ALTER TABLE personal.note ENABLE ROW LEVEL SECURITY;
            ALTER TABLE personal.note FORCE ROW LEVEL SECURITY;
            ALTER TABLE personal.note_version ENABLE ROW LEVEL SECURITY;
            ALTER TABLE personal.note_version FORCE ROW LEVEL SECURITY;

            CREATE POLICY note_owner ON personal.note
                USING (owner_id = personal.current_user_id()) WITH CHECK (owner_id = personal.current_user_id());
            CREATE POLICY note_version_owner ON personal.note_version
                USING (owner_id = personal.current_user_id()) WITH CHECK (owner_id = personal.current_user_id());

            CREATE POLICY note_shared_read ON personal.note FOR SELECT
                USING (note.target_kind = 'Artist' AND EXISTS (
                    SELECT 1 FROM personal.map m JOIN personal.map_node mn ON mn.map_id = m.id
                    WHERE m.share_token = nullif(current_setting('app.share_token', true), '')
                      AND m.owner_id = note.owner_id AND mn.entity_id = note.target_id));
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "note_version",
            schema: "personal");

        migrationBuilder.DropTable(
            name: "note",
            schema: "personal");
    }
}
