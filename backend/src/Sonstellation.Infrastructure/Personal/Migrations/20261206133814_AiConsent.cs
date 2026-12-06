using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sonstellation.Infrastructure.Personal.Migrations;

/// <inheritdoc />
public partial class _20261206133814_AiConsent : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "ai_consent",
            schema: "personal",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                owner_id = table.Column<Guid>(type: "uuid", nullable: false),
                scope = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                granted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                revoked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_ai_consent", x => x.id);
                table.CheckConstraint("ck_ai_consent_scope", "scope IN ('notes', 'personalLinks')");
                table.ForeignKey(
                    name: "fk_ai_consent_user_account_owner_id",
                    column: x => x.owner_id,
                    principalSchema: "personal",
                    principalTable: "user_account",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "narration",
            schema: "personal",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                owner_id = table.Column<Guid>(type: "uuid", nullable: false),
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
                consent_ids = table.Column<Guid[]>(type: "uuid[]", nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_narration", x => x.id);
                table.ForeignKey(
                    name: "fk_narration_user_account_owner_id",
                    column: x => x.owner_id,
                    principalSchema: "personal",
                    principalTable: "user_account",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "ix_ai_consent_owner_scope_granted",
            schema: "personal",
            table: "ai_consent",
            columns: new[] { "owner_id", "scope", "granted_at" });

        migrationBuilder.CreateIndex(
            name: "ux_ai_consent_active",
            schema: "personal",
            table: "ai_consent",
            columns: new[] { "owner_id", "scope" },
            unique: true,
            filter: "revoked_at IS NULL");

        migrationBuilder.CreateIndex(
            name: "ux_narration_owner_cache_key",
            schema: "personal",
            table: "narration",
            columns: new[] { "owner_id", "cache_key" },
            unique: true);

        // FR-111 / NFR-05: forced RLS on both tables. A consent row is never updated except its revocation stamp; narrations are immutable.
        migrationBuilder.Sql("""
            ALTER TABLE personal.ai_consent ENABLE ROW LEVEL SECURITY;
            ALTER TABLE personal.ai_consent FORCE ROW LEVEL SECURITY;
            ALTER TABLE personal.narration ENABLE ROW LEVEL SECURITY;
            ALTER TABLE personal.narration FORCE ROW LEVEL SECURITY;

            CREATE POLICY ai_consent_owner ON personal.ai_consent
                USING (owner_id = personal.current_user_id()) WITH CHECK (owner_id = personal.current_user_id());
            CREATE POLICY narration_owner ON personal.narration
                USING (owner_id = personal.current_user_id()) WITH CHECK (owner_id = personal.current_user_id());

            REVOKE UPDATE, DELETE ON personal.ai_consent FROM sonstellation_personal;
            GRANT UPDATE (revoked_at) ON personal.ai_consent TO sonstellation_personal;
            REVOKE UPDATE ON personal.narration FROM sonstellation_personal;

            -- Art. 7(1) record of consent (security review 3.8, L2): a revocation is stamped once, never undone or moved; rows go only with
            -- the account (the cascade runs as the table owner).
            CREATE FUNCTION personal.ai_consent_revoke_once() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
                IF OLD.revoked_at IS NOT NULL OR NEW.revoked_at IS NULL OR NEW.revoked_at < OLD.granted_at THEN
                    RAISE EXCEPTION 'a consent is revoked once, at or after its grant' USING ERRCODE = 'check_violation';
                END IF;
                RETURN NEW;
            END $$;
            CREATE TRIGGER ai_consent_revoke_once BEFORE UPDATE ON personal.ai_consent
                FOR EACH ROW EXECUTE FUNCTION personal.ai_consent_revoke_once();
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "ai_consent",
            schema: "personal");

        migrationBuilder.DropTable(
            name: "narration",
            schema: "personal");

        migrationBuilder.Sql("DROP FUNCTION IF EXISTS personal.ai_consent_revoke_once();");
    }
}
