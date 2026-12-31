using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Levante.AuditMesh.Persistence.Postgres.Migrations;

/// <inheritdoc />
public partial class _20261231124628_Context : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "context_calls",
            schema: "auditmesh",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                run_id = table.Column<Guid>(type: "uuid", nullable: false),
                server = table.Column<string>(type: "text", nullable: false),
                capability = table.Column<string>(type: "text", nullable: false),
                digest = table.Column<string>(type: "text", nullable: false),
                arguments = table.Column<string>(type: "jsonb", nullable: false),
                units = table.Column<string[]>(type: "text[]", nullable: false),
                status = table.Column<string>(type: "text", nullable: false),
                reason = table.Column<string>(type: "text", nullable: true),
                server_version = table.Column<string>(type: "text", nullable: true),
                requested_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                duration_ms = table.Column<int>(type: "integer", nullable: false),
                sha256 = table.Column<string>(type: "text", nullable: true),
                size = table.Column<int>(type: "integer", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_context_calls", x => x.id);
                table.ForeignKey(
                    name: "FK_context_calls_runs_run_id",
                    column: x => x.run_id,
                    principalSchema: "auditmesh",
                    principalTable: "runs",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_context_calls_run_id",
            schema: "auditmesh",
            table: "context_calls",
            column: "run_id");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "context_calls",
            schema: "auditmesh");
    }
}
