using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Levante.AuditMesh.Persistence.Postgres.Migrations;

/// <inheritdoc />
public partial class _20261231232055_Repairs : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "repair",
            schema: "auditmesh",
            table: "runs",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "patches",
            schema: "auditmesh",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                workspace = table.Column<string>(type: "text", nullable: false),
                finding_id = table.Column<Guid>(type: "uuid", nullable: false),
                finding_version = table.Column<long>(type: "bigint", nullable: false),
                repository = table.Column<string>(type: "text", nullable: false),
                commit = table.Column<string>(type: "text", nullable: false),
                run_id = table.Column<Guid>(type: "uuid", nullable: false),
                status = table.Column<string>(type: "text", nullable: false),
                check = table.Column<string>(type: "text", nullable: false),
                reason = table.Column<string>(type: "text", nullable: true),
                content_hash = table.Column<string>(type: "text", nullable: true),
                destination = table.Column<string>(type: "text", nullable: true),
                requested_by = table.Column<string>(type: "text", nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                approved_by = table.Column<string>(type: "text", nullable: true),
                approved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                withdrawn_by = table.Column<string>(type: "text", nullable: true),
                withdrawn_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                external_id = table.Column<string>(type: "text", nullable: true),
                url = table.Column<string>(type: "text", nullable: true),
                published_commit = table.Column<string>(type: "text", nullable: true),
                attempts = table.Column<int>(type: "integer", nullable: false),
                fencing = table.Column<long>(type: "bigint", nullable: false),
                available_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                lease_expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_patches", x => x.id);
                table.ForeignKey(
                    name: "FK_patches_findings_finding_id",
                    column: x => x.finding_id,
                    principalSchema: "auditmesh",
                    principalTable: "findings",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_patches_runs_run_id",
                    column: x => x.run_id,
                    principalSchema: "auditmesh",
                    principalTable: "runs",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_patches_workspaces_workspace",
                    column: x => x.workspace,
                    principalSchema: "auditmesh",
                    principalTable: "workspaces",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_patches_available_at",
            schema: "auditmesh",
            table: "patches",
            column: "available_at",
            filter: "status IN ('Approved', 'Withdrawing')");

        migrationBuilder.CreateIndex(
            name: "IX_patches_finding_id",
            schema: "auditmesh",
            table: "patches",
            column: "finding_id");

        migrationBuilder.CreateIndex(
            name: "IX_patches_run_id",
            schema: "auditmesh",
            table: "patches",
            column: "run_id");

        migrationBuilder.CreateIndex(
            name: "IX_patches_workspace",
            schema: "auditmesh",
            table: "patches",
            column: "workspace");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "patches",
            schema: "auditmesh");

        migrationBuilder.DropColumn(
            name: "repair",
            schema: "auditmesh",
            table: "runs");
    }
}
