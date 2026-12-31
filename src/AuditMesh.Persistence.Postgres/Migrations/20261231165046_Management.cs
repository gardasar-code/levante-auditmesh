using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Levante.AuditMesh.Persistence.Postgres.Migrations;

/// <inheritdoc />
public partial class _20261231165046_Management : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "group",
            schema: "auditmesh",
            table: "schedules",
            type: "text",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "mode",
            schema: "auditmesh",
            table: "schedules",
            type: "text",
            nullable: false,
            defaultValue: "Full");

        migrationBuilder.AddColumn<string>(
            name: "origin",
            schema: "auditmesh",
            table: "schedules",
            type: "text",
            nullable: false,
            defaultValue: "Settings");

        migrationBuilder.AddColumn<string[]>(
            name: "repositories",
            schema: "auditmesh",
            table: "schedules",
            type: "text[]",
            nullable: false,
            defaultValue: new string[0]);

        migrationBuilder.CreateTable(
            name: "connections",
            schema: "auditmesh",
            columns: table => new
            {
                workspace = table.Column<string>(type: "text", nullable: false),
                server = table.Column<string>(type: "text", nullable: false),
                suspended = table.Column<bool>(type: "boolean", nullable: false),
                version = table.Column<long>(type: "bigint", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_connections", x => new { x.workspace, x.server });
                table.ForeignKey(
                    name: "FK_connections_workspaces_workspace",
                    column: x => x.workspace,
                    principalSchema: "auditmesh",
                    principalTable: "workspaces",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        // The rows of the settings file lack the new columns: without a known hash the next start stores the file again.
        migrationBuilder.Sql("UPDATE auditmesh.workspaces SET configuration_hash = ''");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "connections",
            schema: "auditmesh");

        migrationBuilder.DropColumn(
            name: "group",
            schema: "auditmesh",
            table: "schedules");

        migrationBuilder.DropColumn(
            name: "mode",
            schema: "auditmesh",
            table: "schedules");

        migrationBuilder.DropColumn(
            name: "origin",
            schema: "auditmesh",
            table: "schedules");

        migrationBuilder.DropColumn(
            name: "repositories",
            schema: "auditmesh",
            table: "schedules");
    }
}
