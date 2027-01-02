using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Levante.AuditMesh.Persistence.Postgres.Migrations;

/// <inheritdoc />
public partial class _20270102083228_AlertPeriods : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "alert_periods",
            schema: "auditmesh",
            columns: table => new
            {
                alert = table.Column<string>(type: "text", nullable: false),
                began_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                ended_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_alert_periods", x => new { x.alert, x.began_at });
            });

        migrationBuilder.CreateIndex(
            name: "IX_alert_periods_alert",
            schema: "auditmesh",
            table: "alert_periods",
            column: "alert",
            unique: true,
            filter: "ended_at IS NULL");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "alert_periods",
            schema: "auditmesh");
    }
}
