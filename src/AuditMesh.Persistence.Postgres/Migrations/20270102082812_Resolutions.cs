using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Levante.AuditMesh.Persistence.Postgres.Migrations;

/// <inheritdoc />
public partial class _20270102082812_Resolutions : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "resolution",
            schema: "auditmesh",
            table: "findings",
            type: "text",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "resolution",
            schema: "auditmesh",
            table: "finding_events",
            type: "text",
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "resolution",
            schema: "auditmesh",
            table: "findings");

        migrationBuilder.DropColumn(
            name: "resolution",
            schema: "auditmesh",
            table: "finding_events");
    }
}
