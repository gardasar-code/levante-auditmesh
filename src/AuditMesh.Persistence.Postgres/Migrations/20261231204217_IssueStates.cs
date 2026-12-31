using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Levante.AuditMesh.Persistence.Postgres.Migrations;

/// <inheritdoc />
public partial class _20261231204217_IssueStates : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "checked_at",
            schema: "auditmesh",
            table: "external_issues",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "missing",
            schema: "auditmesh",
            table: "external_issues",
            type: "boolean",
            nullable: false,
            defaultValue: false);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "checked_at",
            schema: "auditmesh",
            table: "external_issues");

        migrationBuilder.DropColumn(
            name: "missing",
            schema: "auditmesh",
            table: "external_issues");
    }
}
