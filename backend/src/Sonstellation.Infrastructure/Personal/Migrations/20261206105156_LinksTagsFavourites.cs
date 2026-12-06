using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sonstellation.Infrastructure.Personal.Migrations;

/// <inheritdoc />
public partial class _20261206105156_LinksTagsFavourites : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "favourite",
            schema: "personal",
            columns: table => new
            {
                owner_id = table.Column<Guid>(type: "uuid", nullable: false),
                artist_id = table.Column<Guid>(type: "uuid", nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_favourite", x => new { x.owner_id, x.artist_id });
                table.ForeignKey(
                    name: "fk_favourite_user_account_owner_id",
                    column: x => x.owner_id,
                    principalSchema: "personal",
                    principalTable: "user_account",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "personal_link",
            schema: "personal",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                owner_id = table.Column<Guid>(type: "uuid", nullable: false),
                artist_low = table.Column<Guid>(type: "uuid", nullable: false),
                artist_high = table.Column<Guid>(type: "uuid", nullable: false),
                label = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_personal_link", x => x.id);
                table.ForeignKey(
                    name: "fk_personal_link_user_account_owner_id",
                    column: x => x.owner_id,
                    principalSchema: "personal",
                    principalTable: "user_account",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "tag",
            schema: "personal",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                owner_id = table.Column<Guid>(type: "uuid", nullable: false),
                name = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                key = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_tag", x => x.id);
                table.UniqueConstraint("ak_tag_id_owner", x => new { x.id, x.owner_id });
                table.ForeignKey(
                    name: "fk_tag_user_account_owner_id",
                    column: x => x.owner_id,
                    principalSchema: "personal",
                    principalTable: "user_account",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "artist_tag",
            schema: "personal",
            columns: table => new
            {
                tag_id = table.Column<Guid>(type: "uuid", nullable: false),
                artist_id = table.Column<Guid>(type: "uuid", nullable: false),
                owner_id = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_artist_tag", x => new { x.tag_id, x.artist_id });
                table.ForeignKey(
                    name: "fk_artist_tag_tag_tag_id_owner_id",
                    columns: x => new { x.tag_id, x.owner_id },
                    principalSchema: "personal",
                    principalTable: "tag",
                    principalColumns: new[] { "id", "owner_id" },
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "ix_artist_tag_owner_artist",
            schema: "personal",
            table: "artist_tag",
            columns: new[] { "owner_id", "artist_id" });

        migrationBuilder.CreateIndex(
            name: "ix_artist_tag_tag_id_owner_id",
            schema: "personal",
            table: "artist_tag",
            columns: new[] { "tag_id", "owner_id" });

        migrationBuilder.CreateIndex(
            name: "ix_personal_link_owner_high",
            schema: "personal",
            table: "personal_link",
            columns: new[] { "owner_id", "artist_high" });

        migrationBuilder.CreateIndex(
            name: "ux_personal_link_pair",
            schema: "personal",
            table: "personal_link",
            columns: new[] { "owner_id", "artist_low", "artist_high" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ux_tag_owner_key",
            schema: "personal",
            table: "tag",
            columns: new[] { "owner_id", "key" },
            unique: true);

        // NFR-05: forced row-level security. Owner policies on all four tables; a share viewer reads the map owner's personal links with both
        // ends on that shared map (D-41, FR-093 "unless the map is shared"); tags and favourites are about the owner and never shared.
        migrationBuilder.Sql("""
            ALTER TABLE personal.personal_link ENABLE ROW LEVEL SECURITY;
            ALTER TABLE personal.personal_link FORCE ROW LEVEL SECURITY;
            ALTER TABLE personal.tag ENABLE ROW LEVEL SECURITY;
            ALTER TABLE personal.tag FORCE ROW LEVEL SECURITY;
            ALTER TABLE personal.artist_tag ENABLE ROW LEVEL SECURITY;
            ALTER TABLE personal.artist_tag FORCE ROW LEVEL SECURITY;
            ALTER TABLE personal.favourite ENABLE ROW LEVEL SECURITY;
            ALTER TABLE personal.favourite FORCE ROW LEVEL SECURITY;

            CREATE POLICY personal_link_owner ON personal.personal_link
                USING (owner_id = personal.current_user_id()) WITH CHECK (owner_id = personal.current_user_id());
            CREATE POLICY tag_owner ON personal.tag
                USING (owner_id = personal.current_user_id()) WITH CHECK (owner_id = personal.current_user_id());
            CREATE POLICY artist_tag_owner ON personal.artist_tag
                USING (owner_id = personal.current_user_id()) WITH CHECK (owner_id = personal.current_user_id());
            CREATE POLICY favourite_owner ON personal.favourite
                USING (owner_id = personal.current_user_id()) WITH CHECK (owner_id = personal.current_user_id());

            CREATE POLICY personal_link_shared_read ON personal.personal_link FOR SELECT
                USING (EXISTS (SELECT 1 FROM personal.map m
                               WHERE m.share_token = nullif(current_setting('app.share_token', true), '') AND m.owner_id = personal_link.owner_id
                                 AND EXISTS (SELECT 1 FROM personal.map_node a WHERE a.map_id = m.id AND a.entity_id = personal_link.artist_low)
                                 AND EXISTS (SELECT 1 FROM personal.map_node b WHERE b.map_id = m.id AND b.entity_id = personal_link.artist_high)));
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "artist_tag",
            schema: "personal");

        migrationBuilder.DropTable(
            name: "favourite",
            schema: "personal");

        migrationBuilder.DropTable(
            name: "personal_link",
            schema: "personal");

        migrationBuilder.DropTable(
            name: "tag",
            schema: "personal");
    }
}
