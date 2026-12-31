using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Levante.AuditMesh.Persistence.Postgres.Migrations;

/// <inheritdoc />
public partial class _20261231193331_Approvals : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "approvals",
            schema: "auditmesh",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                workspace = table.Column<string>(type: "text", nullable: false),
                requester = table.Column<string>(type: "text", nullable: false),
                command = table.Column<string>(type: "text", nullable: false),
                idempotency_key = table.Column<string>(type: "text", nullable: false),
                content_hash = table.Column<string>(type: "text", nullable: false),
                subject = table.Column<string>(type: "text", nullable: false),
                content = table.Column<string>(type: "jsonb", nullable: false),
                right = table.Column<string>(type: "text", nullable: false),
                status = table.Column<string>(type: "text", nullable: false),
                requested_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                decided_by = table.Column<string>(type: "text", nullable: true),
                decided_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_approvals", x => x.id);
                table.ForeignKey(
                    name: "FK_approvals_workspaces_workspace",
                    column: x => x.workspace,
                    principalSchema: "auditmesh",
                    principalTable: "workspaces",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_approvals_requester_command_idempotency_key",
            schema: "auditmesh",
            table: "approvals",
            columns: new[] { "requester", "command", "idempotency_key" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_approvals_workspace",
            schema: "auditmesh",
            table: "approvals",
            column: "workspace");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "approvals",
            schema: "auditmesh");
    }
}
