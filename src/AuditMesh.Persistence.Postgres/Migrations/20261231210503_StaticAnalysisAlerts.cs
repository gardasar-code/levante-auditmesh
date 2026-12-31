using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Levante.AuditMesh.Persistence.Postgres.Migrations;

/// <inheritdoc />
public partial class _20261231210503_StaticAnalysisAlerts : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "alert_imports",
            schema: "auditmesh",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                workspace = table.Column<string>(type: "text", nullable: false),
                repository = table.Column<string>(type: "text", nullable: false),
                source = table.Column<string>(type: "text", nullable: false),
                commit = table.Column<string>(type: "text", nullable: false),
                tool = table.Column<string>(type: "text", nullable: true),
                tool_version = table.Column<string>(type: "text", nullable: true),
                status = table.Column<string>(type: "text", nullable: false),
                reason = table.Column<string>(type: "text", nullable: true),
                total = table.Column<int>(type: "integer", nullable: false),
                kept = table.Column<int>(type: "integer", nullable: false),
                duplicates = table.Column<int>(type: "integer", nullable: false),
                ignored = table.Column<int>(type: "integer", nullable: false),
                unusable = table.Column<int>(type: "integer", nullable: false),
                content_hash = table.Column<string>(type: "text", nullable: false),
                sha256 = table.Column<string>(type: "text", nullable: true),
                created_by = table.Column<string>(type: "text", nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_alert_imports", x => x.id);
                table.ForeignKey(
                    name: "FK_alert_imports_workspaces_workspace",
                    column: x => x.workspace,
                    principalSchema: "auditmesh",
                    principalTable: "workspaces",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "alert_uses",
            schema: "auditmesh",
            columns: table => new
            {
                run_id = table.Column<Guid>(type: "uuid", nullable: false),
                repository = table.Column<string>(type: "text", nullable: false),
                source = table.Column<string>(type: "text", nullable: false),
                tool = table.Column<string>(type: "text", nullable: false),
                tool_version = table.Column<string>(type: "text", nullable: true),
                import_id = table.Column<Guid>(type: "uuid", nullable: true),
                commit = table.Column<string>(type: "text", nullable: true),
                current = table.Column<int>(type: "integer", nullable: false),
                stale = table.Column<int>(type: "integer", nullable: false),
                outside = table.Column<int>(type: "integer", nullable: false),
                duplicates = table.Column<int>(type: "integer", nullable: false),
                matched = table.Column<int>(type: "integer", nullable: true),
                reason = table.Column<string>(type: "text", nullable: true),
                sha256 = table.Column<string>(type: "text", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_alert_uses", x => new { x.run_id, x.repository, x.source, x.tool });
                table.ForeignKey(
                    name: "FK_alert_uses_runs_run_id",
                    column: x => x.run_id,
                    principalSchema: "auditmesh",
                    principalTable: "runs",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_alert_imports_workspace_repository_source_tool",
            schema: "auditmesh",
            table: "alert_imports",
            columns: new[] { "workspace", "repository", "source", "tool" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "alert_imports",
            schema: "auditmesh");

        migrationBuilder.DropTable(
            name: "alert_uses",
            schema: "auditmesh");
    }
}
