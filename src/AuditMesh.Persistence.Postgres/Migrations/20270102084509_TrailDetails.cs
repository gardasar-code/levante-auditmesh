using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Levante.AuditMesh.Persistence.Postgres.Migrations;

/// <inheritdoc />
public partial class _20270102084509_TrailDetails : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "detail",
            schema: "auditmesh",
            table: "audit_log",
            type: "text",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "reference",
            schema: "auditmesh",
            table: "audit_log",
            type: "uuid",
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "detail",
            schema: "auditmesh",
            table: "audit_log");

        migrationBuilder.DropColumn(
            name: "reference",
            schema: "auditmesh",
            table: "audit_log");
    }
}
