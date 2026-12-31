using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Levante.AuditMesh.Persistence.Postgres.Migrations;

/// <inheritdoc />
public partial class _20261231120058_Agents : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "agent_executions",
            schema: "auditmesh",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                run_id = table.Column<Guid>(type: "uuid", nullable: false),
                stage = table.Column<string>(type: "text", nullable: false),
                task_key = table.Column<string>(type: "text", nullable: false),
                provider = table.Column<string>(type: "text", nullable: false),
                provider_version = table.Column<string>(type: "text", nullable: true),
                model = table.Column<string>(type: "text", nullable: true),
                prompt = table.Column<string>(type: "text", nullable: false),
                prompt_version = table.Column<int>(type: "integer", nullable: false),
                instructions_hash = table.Column<string>(type: "text", nullable: false),
                evidence_hash = table.Column<string>(type: "text", nullable: false),
                profile_version = table.Column<int>(type: "integer", nullable: true),
                schema_version = table.Column<int>(type: "integer", nullable: false),
                started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                finished_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                failure = table.Column<string>(type: "text", nullable: true),
                input_tokens = table.Column<long>(type: "bigint", nullable: true),
                cached_input_tokens = table.Column<long>(type: "bigint", nullable: true),
                output_tokens = table.Column<long>(type: "bigint", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_agent_executions", x => x.id);
                table.ForeignKey(
                    name: "FK_agent_executions_runs_run_id",
                    column: x => x.run_id,
                    principalSchema: "auditmesh",
                    principalTable: "runs",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "candidates",
            schema: "auditmesh",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                run_id = table.Column<Guid>(type: "uuid", nullable: false),
                unit_key = table.Column<string>(type: "text", nullable: false),
                rule = table.Column<string>(type: "text", nullable: false),
                details = table.Column<string>(type: "jsonb", nullable: false),
                status = table.Column<string>(type: "text", nullable: false),
                reason = table.Column<string>(type: "text", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_candidates", x => x.id);
                table.ForeignKey(
                    name: "FK_candidates_runs_run_id",
                    column: x => x.run_id,
                    principalSchema: "auditmesh",
                    principalTable: "runs",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_agent_executions_run_id",
            schema: "auditmesh",
            table: "agent_executions",
            column: "run_id");

        migrationBuilder.CreateIndex(
            name: "IX_candidates_run_id",
            schema: "auditmesh",
            table: "candidates",
            column: "run_id");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "agent_executions",
            schema: "auditmesh");

        migrationBuilder.DropTable(
            name: "candidates",
            schema: "auditmesh");
    }
}
