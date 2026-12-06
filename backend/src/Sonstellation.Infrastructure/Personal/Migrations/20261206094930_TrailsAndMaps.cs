using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sonstellation.Infrastructure.Personal.Migrations;

/// <inheritdoc />
public partial class _20261206094930_TrailsAndMaps : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "map",
            schema: "personal",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                owner_id = table.Column<Guid>(type: "uuid", nullable: false),
                name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                description = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                version = table.Column<int>(type: "integer", nullable: false),
                share_token = table.Column<string>(type: "character varying(22)", maxLength: 22, nullable: true),
                shared_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_map", x => x.id);
                table.UniqueConstraint("ak_map_id_owner", x => new { x.id, x.owner_id });
                table.ForeignKey(
                    name: "fk_map_user_account_owner_id",
                    column: x => x.owner_id,
                    principalSchema: "personal",
                    principalTable: "user_account",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "map_node",
            schema: "personal",
            columns: table => new
            {
                map_id = table.Column<Guid>(type: "uuid", nullable: false),
                ordinal = table.Column<int>(type: "integer", nullable: false),
                owner_id = table.Column<Guid>(type: "uuid", nullable: false),
                entity_kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                entity_id = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_map_node", x => new { x.map_id, x.ordinal });
                table.ForeignKey(
                    name: "fk_map_node_map_map_id_owner_id",
                    columns: x => new { x.map_id, x.owner_id },
                    principalSchema: "personal",
                    principalTable: "map",
                    principalColumns: new[] { "id", "owner_id" },
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "trail",
            schema: "personal",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                owner_id = table.Column<Guid>(type: "uuid", nullable: false),
                started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                last_step_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                step_count = table.Column<int>(type: "integer", nullable: false),
                last_entity_kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                last_entity_id = table.Column<Guid>(type: "uuid", nullable: false),
                kept_map_id = table.Column<Guid>(type: "uuid", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_trail", x => x.id);
                table.UniqueConstraint("ak_trail_id_owner", x => new { x.id, x.owner_id });
                table.ForeignKey(
                    name: "fk_trail_maps_kept_map_id",
                    column: x => x.kept_map_id,
                    principalSchema: "personal",
                    principalTable: "map",
                    principalColumn: "id",
                    onDelete: ReferentialAction.SetNull);
                table.ForeignKey(
                    name: "fk_trail_user_account_owner_id",
                    column: x => x.owner_id,
                    principalSchema: "personal",
                    principalTable: "user_account",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "trail_step",
            schema: "personal",
            columns: table => new
            {
                trail_id = table.Column<Guid>(type: "uuid", nullable: false),
                ordinal = table.Column<int>(type: "integer", nullable: false),
                owner_id = table.Column<Guid>(type: "uuid", nullable: false),
                entity_kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                entity_id = table.Column<Guid>(type: "uuid", nullable: false),
                lens = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                year = table.Column<int>(type: "integer", nullable: true),
                at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_trail_step", x => new { x.trail_id, x.ordinal });
                table.ForeignKey(
                    name: "fk_trail_step_trail_trail_id_owner_id",
                    columns: x => new { x.trail_id, x.owner_id },
                    principalSchema: "personal",
                    principalTable: "trail",
                    principalColumns: new[] { "id", "owner_id" },
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "ix_map_owner_updated",
            schema: "personal",
            table: "map",
            columns: new[] { "owner_id", "updated_at" });

        migrationBuilder.CreateIndex(
            name: "ux_map_share_token",
            schema: "personal",
            table: "map",
            column: "share_token",
            unique: true,
            filter: "share_token IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "ix_map_node_map_id_owner_id",
            schema: "personal",
            table: "map_node",
            columns: new[] { "map_id", "owner_id" });

        migrationBuilder.CreateIndex(
            name: "ux_map_node_map_entity",
            schema: "personal",
            table: "map_node",
            columns: new[] { "map_id", "entity_id" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_trail_kept_map_id",
            schema: "personal",
            table: "trail",
            column: "kept_map_id");

        migrationBuilder.CreateIndex(
            name: "ix_trail_owner_last_step",
            schema: "personal",
            table: "trail",
            columns: new[] { "owner_id", "last_step_at" });

        migrationBuilder.CreateIndex(
            name: "ix_trail_unkept_last_step",
            schema: "personal",
            table: "trail",
            column: "last_step_at",
            filter: "kept_map_id IS NULL");

        migrationBuilder.CreateIndex(
            name: "ix_trail_step_trail_id_owner_id",
            schema: "personal",
            table: "trail_step",
            columns: new[] { "trail_id", "owner_id" });

        // NFR-05: forced row-level security on every new table. Owner policy on all four; a share-link viewer may read a shared map and its
        // nodes (D-41); the trail retention may see and delete only unkept trails older than its cut-off (D-38). Steps follow their trail
        // through the foreign key's cascade.
        migrationBuilder.Sql("""
            ALTER TABLE personal.trail ENABLE ROW LEVEL SECURITY;
            ALTER TABLE personal.trail FORCE ROW LEVEL SECURITY;
            ALTER TABLE personal.trail_step ENABLE ROW LEVEL SECURITY;
            ALTER TABLE personal.trail_step FORCE ROW LEVEL SECURITY;
            ALTER TABLE personal.map ENABLE ROW LEVEL SECURITY;
            ALTER TABLE personal.map FORCE ROW LEVEL SECURITY;
            ALTER TABLE personal.map_node ENABLE ROW LEVEL SECURITY;
            ALTER TABLE personal.map_node FORCE ROW LEVEL SECURITY;

            CREATE POLICY trail_owner ON personal.trail
                USING (owner_id = personal.current_user_id()) WITH CHECK (owner_id = personal.current_user_id());
            CREATE POLICY trail_step_owner ON personal.trail_step
                USING (owner_id = personal.current_user_id()) WITH CHECK (owner_id = personal.current_user_id());
            CREATE POLICY map_owner ON personal.map
                USING (owner_id = personal.current_user_id()) WITH CHECK (owner_id = personal.current_user_id());
            CREATE POLICY map_node_owner ON personal.map_node
                USING (owner_id = personal.current_user_id()) WITH CHECK (owner_id = personal.current_user_id());

            CREATE POLICY map_shared_read ON personal.map FOR SELECT
                USING (share_token IS NOT NULL AND share_token = nullif(current_setting('app.share_token', true), ''));
            CREATE POLICY map_node_shared_read ON personal.map_node FOR SELECT
                USING (EXISTS (SELECT 1 FROM personal.map m
                               WHERE m.id = map_id AND m.share_token = nullif(current_setting('app.share_token', true), '')));

            CREATE POLICY trail_retention_read ON personal.trail FOR SELECT
                USING (current_setting('app.purpose', true) = 'trail-retention' AND kept_map_id IS NULL
                       AND last_step_at < nullif(current_setting('app.retention_cutoff', true), '')::timestamptz);
            CREATE POLICY trail_retention_delete ON personal.trail FOR DELETE
                USING (current_setting('app.purpose', true) = 'trail-retention' AND kept_map_id IS NULL
                       AND last_step_at < nullif(current_setting('app.retention_cutoff', true), '')::timestamptz);
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "map_node",
            schema: "personal");

        migrationBuilder.DropTable(
            name: "trail_step",
            schema: "personal");

        migrationBuilder.DropTable(
            name: "trail",
            schema: "personal");

        migrationBuilder.DropTable(
            name: "map",
            schema: "personal");
    }
}
