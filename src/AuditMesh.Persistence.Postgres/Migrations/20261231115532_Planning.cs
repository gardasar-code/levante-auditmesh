using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Levante.AuditMesh.Persistence.Postgres.Migrations;

/// <inheritdoc />
public partial class _20261231115532_Planning : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "analysis_units",
            schema: "auditmesh",
            columns: table => new
            {
                run_id = table.Column<Guid>(type: "uuid", nullable: false),
                key = table.Column<string>(type: "text", nullable: false),
                repository = table.Column<string>(type: "text", nullable: false),
                profile = table.Column<string>(type: "text", nullable: false),
                profile_version = table.Column<int>(type: "integer", nullable: false),
                files = table.Column<string[]>(type: "text[]", nullable: false),
                bytes = table.Column<long>(type: "bigint", nullable: false),
                content_hash = table.Column<string>(type: "text", nullable: false),
                risk = table.Column<int>(type: "integer", nullable: false),
                status = table.Column<string>(type: "text", nullable: false),
                reason = table.Column<string>(type: "text", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_analysis_units", x => new { x.run_id, x.key });
                table.ForeignKey(
                    name: "FK_analysis_units_runs_run_id",
                    column: x => x.run_id,
                    principalSchema: "auditmesh",
                    principalTable: "runs",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "coverage_gaps",
            schema: "auditmesh",
            columns: table => new
            {
                run_id = table.Column<Guid>(type: "uuid", nullable: false),
                repository = table.Column<string>(type: "text", nullable: false),
                kind = table.Column<string>(type: "text", nullable: false),
                reason = table.Column<string>(type: "text", nullable: false),
                files = table.Column<int>(type: "integer", nullable: false),
                examples = table.Column<string[]>(type: "text[]", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_coverage_gaps", x => new { x.run_id, x.repository, x.kind, x.reason });
                table.ForeignKey(
                    name: "FK_coverage_gaps_runs_run_id",
                    column: x => x.run_id,
                    principalSchema: "auditmesh",
                    principalTable: "runs",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_analysis_units_repository_content_hash",
            schema: "auditmesh",
            table: "analysis_units",
            columns: new[] { "repository", "content_hash" },
            filter: "status = 'Checked'");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "analysis_units",
            schema: "auditmesh");

        migrationBuilder.DropTable(
            name: "coverage_gaps",
            schema: "auditmesh");
    }
}
