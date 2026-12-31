using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Levante.AuditMesh.Persistence.Postgres.Migrations;

/// <inheritdoc />
public partial class _20261231122028_Graph : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string[]>(
            name: "related_files",
            schema: "auditmesh",
            table: "analysis_units",
            type: "text[]",
            nullable: false,
            defaultValue: new string[0]);

        migrationBuilder.AddColumn<string>(
            name: "related_repository",
            schema: "auditmesh",
            table: "analysis_units",
            type: "text",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "graph_edges",
            schema: "auditmesh",
            columns: table => new
            {
                run_id = table.Column<Guid>(type: "uuid", nullable: false),
                key = table.Column<string>(type: "text", nullable: false),
                consumer = table.Column<string>(type: "text", nullable: true),
                provider = table.Column<string>(type: "text", nullable: true),
                type = table.Column<string>(type: "text", nullable: false),
                contract = table.Column<string>(type: "text", nullable: false),
                origin = table.Column<string>(type: "text", nullable: false),
                strength = table.Column<string>(type: "text", nullable: false),
                version = table.Column<string>(type: "text", nullable: false),
                consumer_version = table.Column<string>(type: "text", nullable: true),
                provider_version = table.Column<string>(type: "text", nullable: true),
                consumer_commit = table.Column<string>(type: "text", nullable: true),
                provider_commit = table.Column<string>(type: "text", nullable: true),
                consumer_places = table.Column<string>(type: "jsonb", nullable: false),
                provider_places = table.Column<string>(type: "jsonb", nullable: false),
                note = table.Column<string>(type: "text", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_graph_edges", x => new { x.run_id, x.key });
                table.ForeignKey(
                    name: "FK_graph_edges_runs_run_id",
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
            name: "graph_edges",
            schema: "auditmesh");

        migrationBuilder.DropColumn(
            name: "related_files",
            schema: "auditmesh",
            table: "analysis_units");

        migrationBuilder.DropColumn(
            name: "related_repository",
            schema: "auditmesh",
            table: "analysis_units");
    }
}
