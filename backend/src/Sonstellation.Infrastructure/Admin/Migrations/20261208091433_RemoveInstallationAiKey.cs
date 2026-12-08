using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sonstellation.Infrastructure.Admin.Migrations;

/// <inheritdoc />
public partial class _20261208091433_RemoveInstallationAiKey : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // D-57: the installation has no AI key and no global cap any more. IRREVERSIBLE: the stored (encrypted) installation AI keys are
        // deleted and Down does not bring them back — whoever owns such a key enters it again as their own under "AI and your notes".
        // The two settings that existed only for the installation key leave the stored settings; the audit log keeps its history rows.
        migrationBuilder.Sql("""
            DELETE FROM admin.credential WHERE kind IN ('anthropic', 'openai-compatible');
            UPDATE admin.setting SET value = value - 'monthlyCapEur' - 'providerDpaConfirmed'
            WHERE value ? 'monthlyCapEur' OR value ? 'providerDpaConfirmed';
            """);

        migrationBuilder.DropIndex(
            name: "ix_ai_usage_month",
            schema: "admin",
            table: "ai_usage");

        migrationBuilder.CreateIndex(
            name: "ix_ai_usage_bucket_month",
            schema: "admin",
            table: "ai_usage",
            columns: new[] { "bucket", "month" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "ix_ai_usage_bucket_month",
            schema: "admin",
            table: "ai_usage");

        migrationBuilder.CreateIndex(
            name: "ix_ai_usage_month",
            schema: "admin",
            table: "ai_usage",
            column: "month");
    }
}
