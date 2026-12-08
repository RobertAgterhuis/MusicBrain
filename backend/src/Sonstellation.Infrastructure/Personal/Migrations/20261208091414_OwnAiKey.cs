using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sonstellation.Infrastructure.Personal.Migrations;

/// <inheritdoc />
public partial class _20261208091414_OwnAiKey : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "ai_budget",
            schema: "personal",
            columns: table => new
            {
                owner_id = table.Column<Guid>(type: "uuid", nullable: false),
                monthly_cap_eur = table.Column<decimal>(type: "numeric(6,2)", precision: 6, scale: 2, nullable: false),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_ai_budget", x => x.owner_id);
                table.CheckConstraint("ck_ai_budget_cap", "monthly_cap_eur >= 0 AND monthly_cap_eur <= 1000");
                table.ForeignKey(
                    name: "fk_ai_budget_user_account_owner_id",
                    column: x => x.owner_id,
                    principalSchema: "personal",
                    principalTable: "user_account",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "ai_key",
            schema: "personal",
            columns: table => new
            {
                owner_id = table.Column<Guid>(type: "uuid", nullable: false),
                provider = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                endpoint = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                ciphertext = table.Column<string>(type: "text", nullable: false),
                hint = table.Column<string>(type: "character varying(4)", maxLength: 4, nullable: true),
                set_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_ai_key", x => x.owner_id);
                table.CheckConstraint("ck_ai_key_filled", "provider <> '' AND ciphertext <> ''");
                table.ForeignKey(
                    name: "fk_ai_key_user_account_owner_id",
                    column: x => x.owner_id,
                    principalSchema: "personal",
                    principalTable: "user_account",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        // D-57 / NFR-05: forced RLS on both tables, owner only. There is no policy for a share viewer or for trail retention: those
        // sessions have no current user, so they see no key and no budget. The rows go with the account (ON DELETE CASCADE).
        migrationBuilder.Sql("""
            ALTER TABLE personal.ai_key ENABLE ROW LEVEL SECURITY;
            ALTER TABLE personal.ai_key FORCE ROW LEVEL SECURITY;
            ALTER TABLE personal.ai_budget ENABLE ROW LEVEL SECURITY;
            ALTER TABLE personal.ai_budget FORCE ROW LEVEL SECURITY;

            CREATE POLICY ai_key_owner ON personal.ai_key
                USING (owner_id = personal.current_user_id()) WITH CHECK (owner_id = personal.current_user_id());
            CREATE POLICY ai_budget_owner ON personal.ai_budget
                USING (owner_id = personal.current_user_id()) WITH CHECK (owner_id = personal.current_user_id());

            -- A key or a budget never changes owner: the personal role may update every column but owner_id (the upsert of a replaced
            -- key needs UPDATE; the policy's WITH CHECK would refuse a moved row as well).
            REVOKE UPDATE ON personal.ai_key, personal.ai_budget FROM sonstellation_personal;
            GRANT UPDATE (provider, endpoint, ciphertext, hint, set_at) ON personal.ai_key TO sonstellation_personal;
            GRANT UPDATE (monthly_cap_eur, updated_at) ON personal.ai_budget TO sonstellation_personal;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "ai_budget",
            schema: "personal");

        migrationBuilder.DropTable(
            name: "ai_key",
            schema: "personal");
    }
}
