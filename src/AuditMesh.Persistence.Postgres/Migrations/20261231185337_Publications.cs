using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Levante.AuditMesh.Persistence.Postgres.Migrations;

/// <inheritdoc />
public partial class _20261231185337_Publications : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "external_issues",
            schema: "auditmesh",
            columns: table => new
            {
                workspace = table.Column<string>(type: "text", nullable: false),
                destination = table.Column<string>(type: "text", nullable: false),
                finding_id = table.Column<Guid>(type: "uuid", nullable: false),
                external_id = table.Column<string>(type: "text", nullable: false),
                url = table.Column<string>(type: "text", nullable: false),
                content_hash = table.Column<string>(type: "text", nullable: false),
                closed = table.Column<bool>(type: "boolean", nullable: false),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_external_issues", x => new { x.workspace, x.destination, x.finding_id });
                table.ForeignKey(
                    name: "FK_external_issues_findings_finding_id",
                    column: x => x.finding_id,
                    principalSchema: "auditmesh",
                    principalTable: "findings",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "publications",
            schema: "auditmesh",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                workspace = table.Column<string>(type: "text", nullable: false),
                target = table.Column<string>(type: "text", nullable: false),
                destination = table.Column<string>(type: "text", nullable: false),
                repositories = table.Column<string[]>(type: "text[]", nullable: false),
                content = table.Column<string>(type: "jsonb", nullable: false),
                content_hash = table.Column<string>(type: "text", nullable: false),
                created_by = table.Column<string>(type: "text", nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                status = table.Column<string>(type: "text", nullable: false),
                approved_by = table.Column<string>(type: "text", nullable: true),
                approved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_publications", x => x.id);
                table.ForeignKey(
                    name: "FK_publications_workspaces_workspace",
                    column: x => x.workspace,
                    principalSchema: "auditmesh",
                    principalTable: "workspaces",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "deliveries",
            schema: "auditmesh",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                publication_id = table.Column<Guid>(type: "uuid", nullable: false),
                workspace = table.Column<string>(type: "text", nullable: false),
                target = table.Column<string>(type: "text", nullable: false),
                destination = table.Column<string>(type: "text", nullable: false),
                finding_id = table.Column<Guid>(type: "uuid", nullable: false),
                finding_version = table.Column<long>(type: "bigint", nullable: false),
                content = table.Column<string>(type: "jsonb", nullable: false),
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
                table.PrimaryKey("PK_deliveries", x => x.id);
                table.ForeignKey(
                    name: "FK_deliveries_findings_finding_id",
                    column: x => x.finding_id,
                    principalSchema: "auditmesh",
                    principalTable: "findings",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_deliveries_publications_publication_id",
                    column: x => x.publication_id,
                    principalSchema: "auditmesh",
                    principalTable: "publications",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_deliveries_available_at",
            schema: "auditmesh",
            table: "deliveries",
            column: "available_at",
            filter: "status IN ('Pending', 'Sending')");

        migrationBuilder.CreateIndex(
            name: "IX_deliveries_destination_finding_id",
            schema: "auditmesh",
            table: "deliveries",
            columns: new[] { "destination", "finding_id" },
            unique: true,
            filter: "status IN ('Pending', 'Sending')");

        migrationBuilder.CreateIndex(
            name: "IX_deliveries_finding_id",
            schema: "auditmesh",
            table: "deliveries",
            column: "finding_id");

        migrationBuilder.CreateIndex(
            name: "IX_deliveries_publication_id",
            schema: "auditmesh",
            table: "deliveries",
            column: "publication_id");

        migrationBuilder.CreateIndex(
            name: "IX_external_issues_finding_id",
            schema: "auditmesh",
            table: "external_issues",
            column: "finding_id");

        migrationBuilder.CreateIndex(
            name: "IX_publications_workspace",
            schema: "auditmesh",
            table: "publications",
            column: "workspace");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "deliveries",
            schema: "auditmesh");

        migrationBuilder.DropTable(
            name: "external_issues",
            schema: "auditmesh");

        migrationBuilder.DropTable(
            name: "publications",
            schema: "auditmesh");
    }
}
