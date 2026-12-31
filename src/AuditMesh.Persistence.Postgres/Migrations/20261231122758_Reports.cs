using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Levante.AuditMesh.Persistence.Postgres.Migrations;

/// <inheritdoc />
public partial class _20261231122758_Reports : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "run_reports",
            schema: "auditmesh",
            columns: table => new
            {
                run_id = table.Column<Guid>(type: "uuid", nullable: false),
                format = table.Column<string>(type: "text", nullable: false),
                sha256 = table.Column<string>(type: "text", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_run_reports", x => new { x.run_id, x.format });
                table.ForeignKey(
                    name: "FK_run_reports_runs_run_id",
                    column: x => x.run_id,
                    principalSchema: "auditmesh",
                    principalTable: "runs",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "run_reports",
            schema: "auditmesh");
    }
}
