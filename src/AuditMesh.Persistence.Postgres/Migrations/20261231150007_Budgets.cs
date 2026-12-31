using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Levante.AuditMesh.Persistence.Postgres.Migrations;

/// <inheritdoc />
public partial class _20261231150007_Budgets : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "position",
            schema: "auditmesh",
            table: "tasks",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AlterColumn<DateTimeOffset>(
            name: "finished_at",
            schema: "auditmesh",
            table: "agent_executions",
            type: "timestamp with time zone",
            nullable: true,
            oldClrType: typeof(DateTimeOffset),
            oldType: "timestamp with time zone");

        migrationBuilder.AddColumn<long>(
            name: "counted_tokens",
            schema: "auditmesh",
            table: "agent_executions",
            type: "bigint",
            nullable: false,
            defaultValue: 0L);

        migrationBuilder.AddColumn<string>(
            name: "requested_model",
            schema: "auditmesh",
            table: "agent_executions",
            type: "text",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "provider_states",
            schema: "auditmesh",
            columns: table => new
            {
                provider = table.Column<string>(type: "text", nullable: false),
                reason = table.Column<string>(type: "text", nullable: true),
                retry_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                failures = table.Column<int>(type: "integer", nullable: false),
                changed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_provider_states", x => x.provider);
            });

        migrationBuilder.CreateIndex(
            name: "IX_agent_executions_provider_started_at",
            schema: "auditmesh",
            table: "agent_executions",
            columns: new[] { "provider", "started_at" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "provider_states",
            schema: "auditmesh");

        migrationBuilder.DropIndex(
            name: "IX_agent_executions_provider_started_at",
            schema: "auditmesh",
            table: "agent_executions");

        migrationBuilder.DropColumn(
            name: "position",
            schema: "auditmesh",
            table: "tasks");

        migrationBuilder.DropColumn(
            name: "counted_tokens",
            schema: "auditmesh",
            table: "agent_executions");

        migrationBuilder.DropColumn(
            name: "requested_model",
            schema: "auditmesh",
            table: "agent_executions");

        migrationBuilder.AlterColumn<DateTimeOffset>(
            name: "finished_at",
            schema: "auditmesh",
            table: "agent_executions",
            type: "timestamp with time zone",
            nullable: false,
            defaultValue: new DateTimeOffset(new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)),
            oldClrType: typeof(DateTimeOffset),
            oldType: "timestamp with time zone",
            oldNullable: true);
    }
}
