using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sonstellation.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class SearchIndexesNamed : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "ix_artist_search_term_notable_prefix",
                schema: "catalog",
                table: "artist_search_term",
                column: "normalised",
                filter: "notable")
                .Annotation("Npgsql:IndexOperators", new[] { "text_pattern_ops" });

            migrationBuilder.CreateIndex(
                name: "ix_artist_search_term_prefix",
                schema: "catalog",
                table: "artist_search_term",
                column: "normalised")
                .Annotation("Npgsql:IndexOperators", new[] { "text_pattern_ops" });

            migrationBuilder.CreateIndex(
                name: "ix_artist_search_term_trgm",
                schema: "catalog",
                table: "artist_search_term",
                column: "normalised")
                .Annotation("Npgsql:IndexMethod", "gin")
                .Annotation("Npgsql:IndexOperators", new[] { "gin_trgm_ops" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_artist_search_term_notable_prefix",
                schema: "catalog",
                table: "artist_search_term");

            migrationBuilder.DropIndex(
                name: "ix_artist_search_term_prefix",
                schema: "catalog",
                table: "artist_search_term");

            migrationBuilder.DropIndex(
                name: "ix_artist_search_term_trgm",
                schema: "catalog",
                table: "artist_search_term");
        }
    }
}
