using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Levante.AuditMesh.Persistence.Postgres.Migrations;

/// <inheritdoc />
public partial class _20261231195909_CodeFacts : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "code_facts",
            schema: "auditmesh",
            columns: table => new
            {
                run_id = table.Column<Guid>(type: "uuid", nullable: false),
                repository = table.Column<string>(type: "text", nullable: false),
                module = table.Column<string>(type: "text", nullable: false),
                language = table.Column<string>(type: "text", nullable: false),
                workspace = table.Column<string>(type: "text", nullable: false),
                input_hash = table.Column<string>(type: "text", nullable: false),
                sha256 = table.Column<string>(type: "text", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_code_facts", x => new { x.run_id, x.repository, x.language, x.module });
                table.ForeignKey(
                    name: "FK_code_facts_runs_run_id",
                    column: x => x.run_id,
                    principalSchema: "auditmesh",
                    principalTable: "runs",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_code_facts_workspace_repository_input_hash",
            schema: "auditmesh",
            table: "code_facts",
            columns: new[] { "workspace", "repository", "input_hash" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "code_facts",
            schema: "auditmesh");
    }
}
