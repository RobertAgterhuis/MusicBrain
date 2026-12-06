using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sonstellation.Infrastructure.Admin.Migrations;

/// <inheritdoc />
public partial class _20261205141212_AiUsageAndNarrationCache : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(
            name: "narration");

        migrationBuilder.CreateTable(
            name: "ai_usage",
            schema: "admin",
            columns: table => new
            {
                request_id = table.Column<Guid>(type: "uuid", nullable: false),
                bucket = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                day = table.Column<DateOnly>(type: "date", nullable: false),
                month = table.Column<string>(type: "text", nullable: false),
                kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                model = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                status = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                reserved_eur = table.Column<decimal>(type: "numeric(12,4)", precision: 12, scale: 4, nullable: false),
                cost_eur = table.Column<decimal>(type: "numeric(12,4)", precision: 12, scale: 4, nullable: true),
                input_tokens = table.Column<long>(type: "bigint", nullable: true),
                output_tokens = table.Column<long>(type: "bigint", nullable: true),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                settled_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_ai_usage", x => x.request_id);
                table.CheckConstraint("ck_ai_usage_status", "status in ('reserved', 'settled', 'released')");
            });

        migrationBuilder.CreateTable(
            name: "narration_record",
            schema: "narration",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                cache_key = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                subject = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                provider = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                model = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                prompt_version = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                data_version = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                language = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                input_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                segments = table.Column<string>(type: "jsonb", nullable: false),
                segments_dropped = table.Column<int>(type: "integer", nullable: false),
                evidence_coverage = table.Column<double>(type: "double precision", nullable: false),
                input_tokens = table.Column<long>(type: "bigint", nullable: false),
                output_tokens = table.Column<long>(type: "bigint", nullable: false),
                latency_ms = table.Column<long>(type: "bigint", nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_narration_record", x => x.id);
            });

        migrationBuilder.CreateIndex(
            name: "ix_ai_usage_bucket_day_kind",
            schema: "admin",
            table: "ai_usage",
            columns: new[] { "bucket", "day", "kind" });

        migrationBuilder.CreateIndex(
            name: "ix_ai_usage_month",
            schema: "admin",
            table: "ai_usage",
            column: "month");

        migrationBuilder.CreateIndex(
            name: "ux_narration_record_cache_key",
            schema: "narration",
            table: "narration_record",
            column: "cache_key",
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "ai_usage",
            schema: "admin");

        migrationBuilder.DropTable(
            name: "narration_record",
            schema: "narration");
    }
}
