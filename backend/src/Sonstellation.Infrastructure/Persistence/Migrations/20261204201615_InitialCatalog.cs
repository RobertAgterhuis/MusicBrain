using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Sonstellation.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InitialCatalog : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "catalog");

            migrationBuilder.EnsureSchema(
                name: "ingest");

            migrationBuilder.AlterDatabase()
                .Annotation("Npgsql:PostgresExtension:pg_trgm", ",,")
                .Annotation("Npgsql:PostgresExtension:unaccent", ",,")
                .Annotation("Npgsql:PostgresExtension:uuid-ossp", ",,");

            migrationBuilder.CreateTable(
                name: "artist",
                schema: "catalog",
                columns: table => new
                {
                    mbid = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "text", nullable: false),
                    name = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    sort_name = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    disambiguation = table.Column<string>(type: "text", nullable: true),
                    country_code = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: true),
                    begin_year = table.Column<short>(type: "smallint", nullable: true),
                    begin_month = table.Column<short>(type: "smallint", nullable: true),
                    begin_day = table.Column<short>(type: "smallint", nullable: true),
                    end_year = table.Column<short>(type: "smallint", nullable: true),
                    end_month = table.Column<short>(type: "smallint", nullable: true),
                    end_day = table.Column<short>(type: "smallint", nullable: true),
                    ended = table.Column<bool>(type: "boolean", nullable: false),
                    primary_genre_family = table.Column<string>(type: "text", nullable: true),
                    prominence = table.Column<double>(type: "double precision", nullable: false),
                    prominence_version = table.Column<string>(type: "text", nullable: false),
                    wikidata_qid = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    import_run_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_artist", x => x.mbid);
                });

            migrationBuilder.CreateTable(
                name: "artist_genre",
                schema: "catalog",
                columns: table => new
                {
                    artist_mbid = table.Column<Guid>(type: "uuid", nullable: false),
                    genre = table.Column<string>(type: "text", nullable: false),
                    family = table.Column<string>(type: "text", nullable: false),
                    votes = table.Column<int>(type: "integer", nullable: false),
                    license = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_artist_genre", x => new { x.artist_mbid, x.genre });
                });

            migrationBuilder.CreateTable(
                name: "artist_release_group",
                schema: "catalog",
                columns: table => new
                {
                    artist_mbid = table.Column<Guid>(type: "uuid", nullable: false),
                    release_group_mbid = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_artist_release_group", x => new { x.artist_mbid, x.release_group_mbid });
                });

            migrationBuilder.CreateTable(
                name: "data_version",
                schema: "catalog",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false),
                    value = table.Column<string>(type: "text", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_data_version", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "external_link",
                schema: "catalog",
                columns: table => new
                {
                    subject_id = table.Column<Guid>(type: "uuid", nullable: false),
                    url = table.Column<string>(type: "text", nullable: false),
                    kind = table.Column<string>(type: "text", nullable: false),
                    source = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_external_link", x => new { x.subject_id, x.url });
                });

            migrationBuilder.CreateTable(
                name: "import_run",
                schema: "ingest",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    source = table.Column<string>(type: "text", nullable: false),
                    source_version = table.Column<string>(type: "text", nullable: false),
                    pipeline_version = table.Column<string>(type: "text", nullable: false),
                    state = table.Column<string>(type: "text", nullable: false),
                    stage = table.Column<string>(type: "text", nullable: true),
                    requested_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    finished_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    counts = table.Column<string>(type: "jsonb", nullable: true),
                    error = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_import_run", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "import_run_transition",
                schema: "ingest",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    import_run_id = table.Column<Guid>(type: "uuid", nullable: false),
                    at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    from_state = table.Column<string>(type: "text", nullable: false),
                    to_state = table.Column<string>(type: "text", nullable: false),
                    actor = table.Column<string>(type: "text", nullable: false),
                    stage = table.Column<string>(type: "text", nullable: true),
                    detail = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_import_run_transition", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "relation",
                schema: "catalog",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    type = table.Column<string>(type: "text", nullable: false),
                    role = table.Column<string>(type: "text", nullable: true),
                    from_kind = table.Column<string>(type: "text", nullable: false),
                    from_id = table.Column<Guid>(type: "uuid", nullable: false),
                    to_kind = table.Column<string>(type: "text", nullable: false),
                    to_id = table.Column<Guid>(type: "uuid", nullable: false),
                    begin_year = table.Column<short>(type: "smallint", nullable: true),
                    begin_month = table.Column<short>(type: "smallint", nullable: true),
                    begin_day = table.Column<short>(type: "smallint", nullable: true),
                    end_year = table.Column<short>(type: "smallint", nullable: true),
                    end_month = table.Column<short>(type: "smallint", nullable: true),
                    end_day = table.Column<short>(type: "smallint", nullable: true),
                    ended = table.Column<bool>(type: "boolean", nullable: false),
                    source = table.Column<string>(type: "text", nullable: false),
                    source_record_id = table.Column<string>(type: "text", nullable: false),
                    license = table.Column<string>(type: "text", nullable: false),
                    confidence = table.Column<double>(type: "double precision", nullable: false),
                    import_run_id = table.Column<Guid>(type: "uuid", nullable: false),
                    evidence_rule_id = table.Column<string>(type: "text", nullable: true),
                    evidence_rule_version = table.Column<string>(type: "text", nullable: true),
                    evidence_relation_ids = table.Column<Guid[]>(type: "uuid[]", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_relation", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "release_group",
                schema: "catalog",
                columns: table => new
                {
                    mbid = table.Column<Guid>(type: "uuid", nullable: false),
                    title = table.Column<string>(type: "text", nullable: false),
                    kind = table.Column<string>(type: "text", nullable: false),
                    first_year = table.Column<short>(type: "smallint", nullable: true),
                    first_month = table.Column<short>(type: "smallint", nullable: true),
                    first_day = table.Column<short>(type: "smallint", nullable: true),
                    artist_credit = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_release_group", x => x.mbid);
                });

            migrationBuilder.CreateIndex(
                name: "ix_artist_wikidata_qid",
                schema: "catalog",
                table: "artist",
                column: "wikidata_qid");

            migrationBuilder.CreateIndex(
                name: "ix_artist_release_group_release_group_mbid",
                schema: "catalog",
                table: "artist_release_group",
                column: "release_group_mbid");

            migrationBuilder.CreateIndex(
                name: "ix_import_run_source_state",
                schema: "ingest",
                table: "import_run",
                columns: new[] { "source", "state" });

            migrationBuilder.CreateIndex(
                name: "ix_import_run_transition_import_run_id",
                schema: "ingest",
                table: "import_run_transition",
                column: "import_run_id");

            migrationBuilder.CreateIndex(
                name: "ix_relation_from_id_type",
                schema: "catalog",
                table: "relation",
                columns: new[] { "from_id", "type" });

            migrationBuilder.CreateIndex(
                name: "ix_relation_source_source_record_id",
                schema: "catalog",
                table: "relation",
                columns: new[] { "source", "source_record_id" });

            migrationBuilder.CreateIndex(
                name: "ix_relation_to_id_type",
                schema: "catalog",
                table: "relation",
                columns: new[] { "to_id", "type" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "artist",
                schema: "catalog");

            migrationBuilder.DropTable(
                name: "artist_genre",
                schema: "catalog");

            migrationBuilder.DropTable(
                name: "artist_release_group",
                schema: "catalog");

            migrationBuilder.DropTable(
                name: "data_version",
                schema: "catalog");

            migrationBuilder.DropTable(
                name: "external_link",
                schema: "catalog");

            migrationBuilder.DropTable(
                name: "import_run",
                schema: "ingest");

            migrationBuilder.DropTable(
                name: "import_run_transition",
                schema: "ingest");

            migrationBuilder.DropTable(
                name: "relation",
                schema: "catalog");

            migrationBuilder.DropTable(
                name: "release_group",
                schema: "catalog");
        }
    }
}
