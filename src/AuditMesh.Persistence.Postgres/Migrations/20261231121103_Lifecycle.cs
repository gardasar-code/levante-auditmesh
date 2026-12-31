using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Levante.AuditMesh.Persistence.Postgres.Migrations;

/// <inheritdoc />
public partial class _20261231121103_Lifecycle : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "expires_at",
            schema: "auditmesh",
            table: "findings",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "finding_id",
            schema: "auditmesh",
            table: "candidates",
            type: "uuid",
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "expires_at",
            schema: "auditmesh",
            table: "findings");

        migrationBuilder.DropColumn(
            name: "finding_id",
            schema: "auditmesh",
            table: "candidates");
    }
}
