using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Levante.AuditMesh.Persistence.Postgres.Migrations;

/// <inheritdoc />
public partial class _20261231220731_ScaleOut : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "storage",
            schema: "auditmesh",
            columns: table => new
            {
                id = table.Column<int>(type: "integer", nullable: false),
                mark = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_storage", x => x.id);
                table.CheckConstraint("ck_storage_only", "id = 1");
            });

        migrationBuilder.CreateTable(
            name: "workers",
            schema: "auditmesh",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                name = table.Column<string>(type: "text", nullable: false),
                version = table.Column<string>(type: "text", nullable: false),
                slots = table.Column<int>(type: "integer", nullable: false),
                limits = table.Column<string>(type: "text", nullable: false),
                started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                seen_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                problem = table.Column<string>(type: "text", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_workers", x => x.id);
            });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "storage",
            schema: "auditmesh");

        migrationBuilder.DropTable(
            name: "workers",
            schema: "auditmesh");
    }
}
