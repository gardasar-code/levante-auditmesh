using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Levante.AuditMesh.Persistence.Postgres.Migrations;

/// <inheritdoc />
public partial class _20270101221120_SourceCache : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<long>(
            name: "cache_bytes",
            schema: "auditmesh",
            table: "workers",
            type: "bigint",
            nullable: true);

        migrationBuilder.AddColumn<long>(
            name: "cache_free_bytes",
            schema: "auditmesh",
            table: "workers",
            type: "bigint",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "cache_mirrors",
            schema: "auditmesh",
            table: "workers",
            type: "integer",
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "cache_bytes",
            schema: "auditmesh",
            table: "workers");

        migrationBuilder.DropColumn(
            name: "cache_free_bytes",
            schema: "auditmesh",
            table: "workers");

        migrationBuilder.DropColumn(
            name: "cache_mirrors",
            schema: "auditmesh",
            table: "workers");
    }
}
