using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sonstellation.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ArtistSearchTerms : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "artist_search_term",
                schema: "catalog",
                columns: table => new
                {
                    artist_mbid = table.Column<Guid>(type: "uuid", nullable: false),
                    normalised = table.Column<string>(type: "text", nullable: false),
                    term = table.Column<string>(type: "text", nullable: false),
                    origin = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_artist_search_term", x => new { x.artist_mbid, x.normalised });
                });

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
            migrationBuilder.DropTable(
                name: "artist_search_term",
                schema: "catalog");
        }
    }
}
