using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Levante.AuditMesh.Persistence.Postgres.Migrations;

/// <inheritdoc />
public partial class _20261231120554_Verification : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "artifact",
            schema: "auditmesh",
            table: "candidates",
            type: "text",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "verification",
            schema: "auditmesh",
            table: "candidates",
            type: "jsonb",
            nullable: true);

        migrationBuilder.AddColumn<string[]>(
            name: "repositories",
            schema: "auditmesh",
            table: "artifacts",
            type: "text[]",
            nullable: false,
            defaultValue: new string[0]);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "artifact",
            schema: "auditmesh",
            table: "candidates");

        migrationBuilder.DropColumn(
            name: "verification",
            schema: "auditmesh",
            table: "candidates");

        migrationBuilder.DropColumn(
            name: "repositories",
            schema: "auditmesh",
            table: "artifacts");
    }
}
