using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Levante.AuditMesh.Persistence.Postgres.Migrations;

/// <inheritdoc />
public partial class _20270102092344_MissedMoments : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "missed_at",
            schema: "auditmesh",
            table: "schedules",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "missed_count",
            schema: "auditmesh",
            table: "schedules",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<string>(
            name: "missed_reason",
            schema: "auditmesh",
            table: "schedules",
            type: "text",
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "missed_at",
            schema: "auditmesh",
            table: "schedules");

        migrationBuilder.DropColumn(
            name: "missed_count",
            schema: "auditmesh",
            table: "schedules");

        migrationBuilder.DropColumn(
            name: "missed_reason",
            schema: "auditmesh",
            table: "schedules");
    }
}
