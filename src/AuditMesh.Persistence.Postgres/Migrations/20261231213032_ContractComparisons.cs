using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Levante.AuditMesh.Persistence.Postgres.Migrations;

/// <inheritdoc />
public partial class _20261231213032_ContractComparisons : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "comparisons",
            schema: "auditmesh",
            table: "graph_edges",
            type: "jsonb",
            nullable: false,
            defaultValueSql: "'[]'");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "comparisons",
            schema: "auditmesh",
            table: "graph_edges");
    }
}
