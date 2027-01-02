using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Levante.AuditMesh.Persistence.Postgres.Migrations;

/// <inheritdoc />
public partial class _20270102090820_Refusals : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "refusal_reason",
            schema: "auditmesh",
            table: "publications",
            type: "text",
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "refused_at",
            schema: "auditmesh",
            table: "publications",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "refused_by",
            schema: "auditmesh",
            table: "publications",
            type: "text",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "withdrawal_reason",
            schema: "auditmesh",
            table: "patches",
            type: "text",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "reference",
            schema: "auditmesh",
            table: "approvals",
            type: "uuid",
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "refusal_reason",
            schema: "auditmesh",
            table: "publications");

        migrationBuilder.DropColumn(
            name: "refused_at",
            schema: "auditmesh",
            table: "publications");

        migrationBuilder.DropColumn(
            name: "refused_by",
            schema: "auditmesh",
            table: "publications");

        migrationBuilder.DropColumn(
            name: "withdrawal_reason",
            schema: "auditmesh",
            table: "patches");

        migrationBuilder.DropColumn(
            name: "reference",
            schema: "auditmesh",
            table: "approvals");
    }
}
