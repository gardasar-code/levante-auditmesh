using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Levante.AuditMesh.Persistence.Postgres.Migrations
{
    /// <inheritdoc />
    public partial class Initial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "auditmesh");

            migrationBuilder.CreateTable(
                name: "audit_log",
                schema: "auditmesh",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    actor = table.Column<string>(type: "text", nullable: false),
                    channel = table.Column<string>(type: "text", nullable: false),
                    command = table.Column<string>(type: "text", nullable: false),
                    subject = table.Column<string>(type: "text", nullable: false),
                    outcome = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_audit_log", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "commands",
                schema: "auditmesh",
                columns: table => new
                {
                    actor = table.Column<string>(type: "text", nullable: false),
                    command = table.Column<string>(type: "text", nullable: false),
                    idempotency_key = table.Column<string>(type: "text", nullable: false),
                    content_hash = table.Column<string>(type: "text", nullable: false),
                    result = table.Column<string>(type: "jsonb", nullable: false),
                    at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_commands", x => new { x.actor, x.command, x.idempotency_key });
                });

            migrationBuilder.CreateTable(
                name: "workspaces",
                schema: "auditmesh",
                columns: table => new
                {
                    id = table.Column<string>(type: "text", nullable: false),
                    configuration = table.Column<string>(type: "jsonb", nullable: false),
                    configuration_hash = table.Column<string>(type: "text", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_workspaces", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "artifacts",
                schema: "auditmesh",
                columns: table => new
                {
                    workspace = table.Column<string>(type: "text", nullable: false),
                    sha256 = table.Column<string>(type: "text", nullable: false),
                    media_type = table.Column<string>(type: "text", nullable: false),
                    size = table.Column<long>(type: "bigint", nullable: false),
                    sensitivity = table.Column<string>(type: "text", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_artifacts", x => new { x.workspace, x.sha256 });
                    table.ForeignKey(
                        name: "FK_artifacts_workspaces_workspace",
                        column: x => x.workspace,
                        principalSchema: "auditmesh",
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "findings",
                schema: "auditmesh",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace = table.Column<string>(type: "text", nullable: false),
                    fingerprint = table.Column<string>(type: "text", nullable: false),
                    repositories = table.Column<string[]>(type: "text[]", nullable: false),
                    rule = table.Column<string>(type: "text", nullable: false),
                    title = table.Column<string>(type: "text", nullable: false),
                    severity = table.Column<string>(type: "text", nullable: false),
                    confidence = table.Column<string>(type: "text", nullable: false),
                    status = table.Column<string>(type: "text", nullable: false),
                    first_observed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    last_observed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    last_verified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    version = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_findings", x => x.id);
                    table.ForeignKey(
                        name: "FK_findings_workspaces_workspace",
                        column: x => x.workspace,
                        principalSchema: "auditmesh",
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "repositories",
                schema: "auditmesh",
                columns: table => new
                {
                    workspace = table.Column<string>(type: "text", nullable: false),
                    id = table.Column<string>(type: "text", nullable: false),
                    active = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_repositories", x => new { x.workspace, x.id });
                    table.ForeignKey(
                        name: "FK_repositories_workspaces_workspace",
                        column: x => x.workspace,
                        principalSchema: "auditmesh",
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "runs",
                schema: "auditmesh",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace = table.Column<string>(type: "text", nullable: false),
                    repositories = table.Column<string[]>(type: "text[]", nullable: false),
                    mode = table.Column<string>(type: "text", nullable: false),
                    trigger = table.Column<string>(type: "text", nullable: false),
                    trigger_key = table.Column<string>(type: "text", nullable: false),
                    schedule_id = table.Column<string>(type: "text", nullable: true),
                    requested_by = table.Column<string>(type: "text", nullable: false),
                    configuration = table.Column<string>(type: "jsonb", nullable: false),
                    configuration_hash = table.Column<string>(type: "text", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    finished_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    status = table.Column<string>(type: "text", nullable: false),
                    status_reason = table.Column<string>(type: "text", nullable: true),
                    cancel_requested = table.Column<bool>(type: "boolean", nullable: false),
                    version = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_runs", x => x.id);
                    table.ForeignKey(
                        name: "FK_runs_workspaces_workspace",
                        column: x => x.workspace,
                        principalSchema: "auditmesh",
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "schedules",
                schema: "auditmesh",
                columns: table => new
                {
                    workspace = table.Column<string>(type: "text", nullable: false),
                    id = table.Column<string>(type: "text", nullable: false),
                    cron = table.Column<string>(type: "text", nullable: false),
                    time_zone = table.Column<string>(type: "text", nullable: false),
                    paused = table.Column<bool>(type: "boolean", nullable: false),
                    active = table.Column<bool>(type: "boolean", nullable: false),
                    version = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_schedules", x => new { x.workspace, x.id });
                    table.ForeignKey(
                        name: "FK_schedules_workspaces_workspace",
                        column: x => x.workspace,
                        principalSchema: "auditmesh",
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "finding_aliases",
                schema: "auditmesh",
                columns: table => new
                {
                    workspace = table.Column<string>(type: "text", nullable: false),
                    fingerprint = table.Column<string>(type: "text", nullable: false),
                    finding_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_finding_aliases", x => new { x.workspace, x.fingerprint });
                    table.ForeignKey(
                        name: "FK_finding_aliases_findings_finding_id",
                        column: x => x.finding_id,
                        principalSchema: "auditmesh",
                        principalTable: "findings",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "finding_events",
                schema: "auditmesh",
                columns: table => new
                {
                    finding_id = table.Column<Guid>(type: "uuid", nullable: false),
                    version = table.Column<long>(type: "bigint", nullable: false),
                    at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    actor = table.Column<string>(type: "text", nullable: false),
                    status = table.Column<string>(type: "text", nullable: false),
                    reason = table.Column<string>(type: "text", nullable: true),
                    run_id = table.Column<Guid>(type: "uuid", nullable: true),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_finding_events", x => new { x.finding_id, x.version });
                    table.ForeignKey(
                        name: "FK_finding_events_findings_finding_id",
                        column: x => x.finding_id,
                        principalSchema: "auditmesh",
                        principalTable: "findings",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_finding_events_runs_run_id",
                        column: x => x.run_id,
                        principalSchema: "auditmesh",
                        principalTable: "runs",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "finding_occurrences",
                schema: "auditmesh",
                columns: table => new
                {
                    finding_id = table.Column<Guid>(type: "uuid", nullable: false),
                    run_id = table.Column<Guid>(type: "uuid", nullable: false),
                    details = table.Column<string>(type: "jsonb", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_finding_occurrences", x => new { x.finding_id, x.run_id });
                    table.ForeignKey(
                        name: "FK_finding_occurrences_findings_finding_id",
                        column: x => x.finding_id,
                        principalSchema: "auditmesh",
                        principalTable: "findings",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_finding_occurrences_runs_run_id",
                        column: x => x.run_id,
                        principalSchema: "auditmesh",
                        principalTable: "runs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "run_snapshots",
                schema: "auditmesh",
                columns: table => new
                {
                    run_id = table.Column<Guid>(type: "uuid", nullable: false),
                    repository = table.Column<string>(type: "text", nullable: false),
                    @ref = table.Column<string>(name: "ref", type: "text", nullable: false),
                    commit = table.Column<string>(type: "text", nullable: false),
                    tree = table.Column<string>(type: "text", nullable: false),
                    baseline = table.Column<string>(type: "text", nullable: true),
                    full_reason = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_run_snapshots", x => new { x.run_id, x.repository });
                    table.ForeignKey(
                        name: "FK_run_snapshots_runs_run_id",
                        column: x => x.run_id,
                        principalSchema: "auditmesh",
                        principalTable: "runs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "tasks",
                schema: "auditmesh",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    run_id = table.Column<Guid>(type: "uuid", nullable: false),
                    stage = table.Column<int>(type: "integer", nullable: false),
                    key = table.Column<string>(type: "text", nullable: false),
                    input = table.Column<string>(type: "jsonb", nullable: false),
                    status = table.Column<string>(type: "text", nullable: false),
                    attempts = table.Column<int>(type: "integer", nullable: false),
                    max_attempts = table.Column<int>(type: "integer", nullable: false),
                    available_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    lease_owner = table.Column<string>(type: "text", nullable: true),
                    lease_expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    fencing = table.Column<long>(type: "bigint", nullable: false),
                    result = table.Column<string>(type: "jsonb", nullable: true),
                    error = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_tasks", x => x.id);
                    table.CheckConstraint("ck_tasks_lease", "(status = 'Leased') = (lease_owner IS NOT NULL AND lease_expires_at IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_tasks_runs_run_id",
                        column: x => x.run_id,
                        principalSchema: "auditmesh",
                        principalTable: "runs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "task_attempts",
                schema: "auditmesh",
                columns: table => new
                {
                    task_id = table.Column<Guid>(type: "uuid", nullable: false),
                    fencing = table.Column<long>(type: "bigint", nullable: false),
                    worker = table.Column<string>(type: "text", nullable: false),
                    started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    finished_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    outcome = table.Column<string>(type: "text", nullable: true),
                    error = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_task_attempts", x => new { x.task_id, x.fencing });
                    table.ForeignKey(
                        name: "FK_task_attempts_tasks_task_id",
                        column: x => x.task_id,
                        principalSchema: "auditmesh",
                        principalTable: "tasks",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_artifacts_expires_at",
                schema: "auditmesh",
                table: "artifacts",
                column: "expires_at");

            migrationBuilder.CreateIndex(
                name: "IX_audit_log_at",
                schema: "auditmesh",
                table: "audit_log",
                column: "at");

            migrationBuilder.CreateIndex(
                name: "IX_finding_aliases_finding_id",
                schema: "auditmesh",
                table: "finding_aliases",
                column: "finding_id");

            migrationBuilder.CreateIndex(
                name: "IX_finding_events_run_id",
                schema: "auditmesh",
                table: "finding_events",
                column: "run_id");

            migrationBuilder.CreateIndex(
                name: "IX_finding_occurrences_run_id",
                schema: "auditmesh",
                table: "finding_occurrences",
                column: "run_id");

            migrationBuilder.CreateIndex(
                name: "IX_findings_workspace_fingerprint",
                schema: "auditmesh",
                table: "findings",
                columns: new[] { "workspace", "fingerprint" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_findings_workspace_status",
                schema: "auditmesh",
                table: "findings",
                columns: new[] { "workspace", "status" });

            migrationBuilder.CreateIndex(
                name: "IX_runs_workspace_created_at",
                schema: "auditmesh",
                table: "runs",
                columns: new[] { "workspace", "created_at" });

            migrationBuilder.CreateIndex(
                name: "IX_runs_workspace_trigger_key",
                schema: "auditmesh",
                table: "runs",
                columns: new[] { "workspace", "trigger_key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_tasks_available_at",
                schema: "auditmesh",
                table: "tasks",
                column: "available_at",
                filter: "status IN ('Pending', 'Leased')");

            migrationBuilder.CreateIndex(
                name: "IX_tasks_run_id_stage_key",
                schema: "auditmesh",
                table: "tasks",
                columns: new[] { "run_id", "stage", "key" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "artifacts",
                schema: "auditmesh");

            migrationBuilder.DropTable(
                name: "audit_log",
                schema: "auditmesh");

            migrationBuilder.DropTable(
                name: "commands",
                schema: "auditmesh");

            migrationBuilder.DropTable(
                name: "finding_aliases",
                schema: "auditmesh");

            migrationBuilder.DropTable(
                name: "finding_events",
                schema: "auditmesh");

            migrationBuilder.DropTable(
                name: "finding_occurrences",
                schema: "auditmesh");

            migrationBuilder.DropTable(
                name: "repositories",
                schema: "auditmesh");

            migrationBuilder.DropTable(
                name: "run_snapshots",
                schema: "auditmesh");

            migrationBuilder.DropTable(
                name: "schedules",
                schema: "auditmesh");

            migrationBuilder.DropTable(
                name: "task_attempts",
                schema: "auditmesh");

            migrationBuilder.DropTable(
                name: "findings",
                schema: "auditmesh");

            migrationBuilder.DropTable(
                name: "tasks",
                schema: "auditmesh");

            migrationBuilder.DropTable(
                name: "runs",
                schema: "auditmesh");

            migrationBuilder.DropTable(
                name: "workspaces",
                schema: "auditmesh");
        }
    }
}
