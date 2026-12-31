using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Levante.AuditMesh.Persistence.Postgres.Migrations;

/// <inheritdoc />
public partial class _20261231202142_WebhooksAndNotifications : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "pinned_commit",
            schema: "auditmesh",
            table: "runs",
            type: "text",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "pinned_ref",
            schema: "auditmesh",
            table: "runs",
            type: "text",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "proposal",
            schema: "auditmesh",
            table: "runs",
            type: "integer",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "notification_targets",
            schema: "auditmesh",
            columns: table => new
            {
                workspace = table.Column<string>(type: "text", nullable: false),
                id = table.Column<string>(type: "text", nullable: false),
                since = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_notification_targets", x => new { x.workspace, x.id });
                table.ForeignKey(
                    name: "FK_notification_targets_workspaces_workspace",
                    column: x => x.workspace,
                    principalSchema: "auditmesh",
                    principalTable: "workspaces",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "notifications",
            schema: "auditmesh",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                workspace = table.Column<string>(type: "text", nullable: false),
                target = table.Column<string>(type: "text", nullable: false),
                @event = table.Column<string>(name: "event", type: "text", nullable: false),
                subject_id = table.Column<Guid>(type: "uuid", nullable: false),
                subject_version = table.Column<long>(type: "bigint", nullable: false),
                content = table.Column<string>(type: "text", nullable: false),
                status = table.Column<string>(type: "text", nullable: false),
                attempts = table.Column<int>(type: "integer", nullable: false),
                fencing = table.Column<long>(type: "bigint", nullable: false),
                available_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                lease_expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                reason = table.Column<string>(type: "text", nullable: true),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                finished_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_notifications", x => x.id);
                table.ForeignKey(
                    name: "FK_notifications_workspaces_workspace",
                    column: x => x.workspace,
                    principalSchema: "auditmesh",
                    principalTable: "workspaces",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_notifications_available_at",
            schema: "auditmesh",
            table: "notifications",
            column: "available_at",
            filter: "status IN ('Pending', 'Sending')");

        migrationBuilder.CreateIndex(
            name: "IX_notifications_workspace_target_event_subject_id_subject_ver~",
            schema: "auditmesh",
            table: "notifications",
            columns: new[] { "workspace", "target", "event", "subject_id", "subject_version" },
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "notification_targets",
            schema: "auditmesh");

        migrationBuilder.DropTable(
            name: "notifications",
            schema: "auditmesh");

        migrationBuilder.DropColumn(
            name: "pinned_commit",
            schema: "auditmesh",
            table: "runs");

        migrationBuilder.DropColumn(
            name: "pinned_ref",
            schema: "auditmesh",
            table: "runs");

        migrationBuilder.DropColumn(
            name: "proposal",
            schema: "auditmesh",
            table: "runs");
    }
}
