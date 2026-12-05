using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sonstellation.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class DiscographyPosition : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "position",
                schema: "catalog",
                table: "artist_release_group",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            // Backfill with the same order as ingest (discography-order-v1, project.sql), so a database migrates without a re-import.
            migrationBuilder.Sql("""
                UPDATE catalog.artist_release_group t SET position = r.position
                FROM (SELECT a.artist_mbid, a.release_group_mbid,
                             row_number() OVER (PARTITION BY a.artist_mbid
                                                ORDER BY array_position(ARRAY['Album','Ep','SingleRelease','Broadcast','Other'], g.kind), g.first_year NULLS LAST,
                                                         g.first_month NULLS FIRST, g.first_day NULLS FIRST, g.title COLLATE "C", g.mbid)::int AS position
                      FROM catalog.artist_release_group a JOIN catalog.release_group g ON g.mbid = a.release_group_mbid) r
                WHERE t.artist_mbid = r.artist_mbid AND t.release_group_mbid = r.release_group_mbid;
                """);

            migrationBuilder.CreateIndex(
                name: "ix_artist_release_group_position",
                schema: "catalog",
                table: "artist_release_group",
                columns: new[] { "artist_mbid", "position" });

            // Fresh statistics for the new column, or the planner guesses a seq scan for the discography page.
            migrationBuilder.Sql("ANALYZE catalog.artist_release_group;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_artist_release_group_position",
                schema: "catalog",
                table: "artist_release_group");

            migrationBuilder.DropColumn(
                name: "position",
                schema: "catalog",
                table: "artist_release_group");
        }
    }
}
