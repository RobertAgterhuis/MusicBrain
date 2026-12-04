using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sonstellation.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class SearchNotableTerms : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_artist_search_term_trgm",
                schema: "catalog",
                table: "artist_search_term");

            migrationBuilder.AddColumn<bool>(
                name: "notable",
                schema: "catalog",
                table: "artist_search_term",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateIndex(
                name: "ix_artist_search_term_notable_trgm",
                schema: "catalog",
                table: "artist_search_term",
                column: "normalised",
                filter: "notable")
                .Annotation("Npgsql:IndexMethod", "gin")
                .Annotation("Npgsql:IndexOperators", new[] { "gin_trgm_ops" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_artist_search_term_notable_trgm",
                schema: "catalog",
                table: "artist_search_term");

            migrationBuilder.DropColumn(
                name: "notable",
                schema: "catalog",
                table: "artist_search_term");

            migrationBuilder.CreateIndex(
                name: "ix_artist_search_term_trgm",
                schema: "catalog",
                table: "artist_search_term",
                column: "normalised")
                .Annotation("Npgsql:IndexMethod", "gin")
                .Annotation("Npgsql:IndexOperators", new[] { "gin_trgm_ops" });
        }
    }
}
