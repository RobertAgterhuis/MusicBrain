using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sonstellation.Infrastructure.Personal.Migrations;

/// <inheritdoc />
public partial class _20261206101645_KeptTrailFollowsMap : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "fk_trail_maps_kept_map_id",
            schema: "personal",
            table: "trail");

        migrationBuilder.AddForeignKey(
            name: "fk_trail_maps_kept_map_id",
            schema: "personal",
            table: "trail",
            column: "kept_map_id",
            principalSchema: "personal",
            principalTable: "map",
            principalColumn: "id",
            onDelete: ReferentialAction.Cascade);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "fk_trail_maps_kept_map_id",
            schema: "personal",
            table: "trail");

        migrationBuilder.AddForeignKey(
            name: "fk_trail_maps_kept_map_id",
            schema: "personal",
            table: "trail",
            column: "kept_map_id",
            principalSchema: "personal",
            principalTable: "map",
            principalColumn: "id",
            onDelete: ReferentialAction.SetNull);
    }
}
