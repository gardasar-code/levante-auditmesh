using System.ComponentModel;
using System.Text;
using Levante.AuditMesh.Application;
using Levante.AuditMesh.Application.Access;
using Levante.AuditMesh.Application.Artifacts;
using Levante.AuditMesh.Application.Findings;
using Levante.AuditMesh.Application.Queries;
using Levante.AuditMesh.Application.Repairs;
using Levante.AuditMesh.Application.Runs;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Findings;
using Levante.AuditMesh.Domain.Runs;
using Levante.AuditMesh.Host.Access;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Net.Http.Headers;

namespace Levante.AuditMesh.Host.Api;

/// <summary>REST version 1. Only a translation: rights, bounds and rules are in the use cases, which MCP uses too.</summary>
internal static class AuditEndpoints
{
    internal const string KeyHeader = "Idempotency-Key";
    internal const string KeyText = "Chosen by the caller. The same key with the same request returns the first answer.";
    internal const string CursorText = "nextCursor of the previous page.";
    private const string FileText = "A part of the path of a file. No unit: the file was excluded, or the commit does not have it.";
    internal const string LimitText = "1 to 200, 50 by default.";

    public static void MapAuditApi(this WebApplication app)
    {
        var api = app.MapGroup("/api/v1")
            .ProducesProblem(StatusCodes.Status400BadRequest).ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden).ProducesProblem(StatusCodes.Status404NotFound)
            .AddEndpointFilter(static async (context, next) =>
            {
                context.HttpContext.Response.Headers.CacheControl = "no-store";
                context.HttpContext.Response.Headers.XContentTypeOptions = "nosniff";
                return await next(context);
            });
        api.MapGet("/system", static () => ProductInfo.Current).AllowAnonymous().WithName("getSystem").WithTags("System");
        api.MapGet("/me", static (AccessContext access) => Caller.From(access)).WithName("getCaller").WithTags("System");
        api.MapGet("/providers", static (AccessContext access, AuditQueries queries, CancellationToken ct) => queries.ListProvidersAsync(access, ct))
            .WithName("listProviders").WithTags("System");
        ManagementEndpoints.MapInstallation(api);
        api.MapGet("/workspaces", static (AccessContext access, AuditQueries queries, CancellationToken ct) => queries.ListWorkspacesAsync(access, ct))
            .WithName("listWorkspaces").WithTags("Workspaces");

        var workspace = api.MapGroup("/workspaces/{workspace}");
        workspace.MapGet("/", static (WorkspaceId workspace, AccessContext access, AuditQueries queries, CancellationToken ct) => queries.GetWorkspaceAsync(access, workspace, ct))
            .WithName("getWorkspace").WithTags("Workspaces");
        workspace.MapGet("/settings", static (WorkspaceId workspace, AccessContext access, AuditQueries queries, CancellationToken ct) => queries.GetSettingsAsync(access, workspace, ct))
            .WithName("getWorkspaceSettings").WithTags("Workspaces").WithSummary("The settings the next audit uses, with all defaults. Without addresses and names of credentials.");
        workspace.MapGet("/overview", static (
                WorkspaceId workspace, [Description("Length of the period, 1 to 365, 30 by default.")] int? days, AccessContext access, OverviewQueries queries, CancellationToken ct) =>
                queries.GetAsync(access, workspace, days, ct))
            .WithName("getOverview").WithTags("Workspaces").WithSummary("The state of the workspace in numbers. A list with the same filter has as many items.");
        workspace.MapGet("/trends", static (
                WorkspaceId workspace, [Description("Length of one period, 1 to 365, 30 by default.")] int? days, RepositoryId? repository,
                AccessContext access, HistoryQueries queries, CancellationToken ct) =>
                queries.GetTrendsAsync(access, workspace, days, repository, ct))
            .WithName("getTrends").WithTags("Workspaces").WithSummary("The last period and the one before it, over the repositories that were checked completely in both.");
        workspace.MapGet("/repositories", static (WorkspaceId workspace, AccessContext access, OverviewQueries queries, CancellationToken ct) =>
                queries.ListRepositoriesAsync(access, workspace, ct))
            .WithName("listRepositories").WithTags("Workspaces").WithSummary("Repositories with their last audit and their open findings.");
        ManagementEndpoints.MapWorkspace(workspace);
        PublicationEndpoints.Map(workspace);
        PatchEndpoints.Map(workspace);
        ApprovalEndpoints.Map(workspace);
        AlertEndpoints.Map(workspace);
        workspace.MapPost("/schedules/{schedule}/pause", static (
                WorkspaceId workspace, string schedule, PauseScheduleRequest request, [FromHeader(Name = KeyHeader), Description(KeyText)] string key,
                AccessContext access, RunCommands commands, CancellationToken ct) =>
                commands.PauseAsync(access, new PauseSchedule(key, workspace, schedule, request.Paused, request.ExpectedVersion), ct))
            .WithName("pauseSchedule").WithTags("Schedules").ProducesConflicts();
        MapRuns(workspace.MapGroup("/runs").WithTags("Runs"));
        MapFindings(workspace.MapGroup("/findings").WithTags("Findings"));
        workspace.MapGet("/artifacts/{sha256}", static async (
                WorkspaceId workspace, string sha256, AccessContext access, ArtifactService artifacts, CancellationToken ct) =>
                ToFile(await artifacts.ReadAsync(access, workspace, sha256, ct), sha256))
            .WithName("getArtifact").WithTags("Findings").WithSummary("An evidence file or a report by its hash.").Produces<byte[]>(StatusCodes.Status200OK, "application/octet-stream");
    }

    private static void MapRuns(RouteGroupBuilder runs)
    {
        runs.MapPost("/", static async Task<Accepted<RunReference>> (
                WorkspaceId workspace, StartRunRequest request, [FromHeader(Name = KeyHeader), Description(KeyText)] string key,
                AccessContext access, RunCommands commands, CancellationToken ct) =>
            {
                var run = await commands.StartAsync(
                    access,
                    new StartRun
                    {
                        IdempotencyKey = key,
                        Workspace = workspace,
                        Mode = request.Mode,
                        Group = request.Group,
                        Repositories = request.Repositories,
                        Agent = request.Agent,
                        MaxTokens = request.MaxTokens,
                    },
                    ct);
                return TypedResults.Accepted($"/api/v1/workspaces/{workspace}/runs/{run.Id}", run);
            })
            .WithName("startRun").ProducesProblem(StatusCodes.Status429TooManyRequests).ProducesConflicts();
        runs.MapGet("/", static (
                WorkspaceId workspace, Choice<RunStatus>? status, RepositoryId? repository, [Description("Created then or later.")] DateTimeOffset? since,
                [Description(CursorText)] string? cursor, [Description(LimitText)] int? limit,
                AccessContext access, AuditQueries queries, CancellationToken ct) =>
                queries.ListRunsAsync(access, workspace, new RunFilter(status?.Value, repository, since?.ToUniversalTime()), PageRequest.Create(cursor, limit), ct))
            .WithName("listRuns").WithSummary("The newest first.");
        runs.MapGet("/{id:guid}", static (WorkspaceId workspace, Guid id, AccessContext access, AuditQueries queries, CancellationToken ct) => queries.GetRunAsync(access, workspace, id, ct))
            .WithName("getRun");
        runs.MapPost("/{id:guid}/cancel", static (
                WorkspaceId workspace, Guid id, [FromHeader(Name = KeyHeader), Description(KeyText)] string key, AccessContext access, RunCommands commands, CancellationToken ct) =>
                commands.CancelAsync(access, new CancelRun(key, workspace, id), ct))
            .WithName("cancelRun").ProducesConflicts();
        runs.MapPost("/{id:guid}/resume", static (
                WorkspaceId workspace, Guid id, [FromHeader(Name = KeyHeader), Description(KeyText)] string key, AccessContext access, RunCommands commands, CancellationToken ct) =>
                commands.ResumeAsync(access, new ResumeRun(key, workspace, id), ct))
            .WithName("resumeRun").WithSummary("Continues a blocked or deferred run.").ProducesConflicts();
        runs.MapPost("/{id:guid}/finish", static (
                WorkspaceId workspace, Guid id, [FromHeader(Name = KeyHeader), Description(KeyText)] string key, AccessContext access, RunCommands commands, CancellationToken ct) =>
                commands.FinishAsync(access, new FinishRun(key, workspace, id), ct))
            .WithName("finishRun").WithSummary("Ends a blocked or deferred run with the answers it has. The rest counts as not checked.").ProducesConflicts();
        runs.MapGet("/{id:guid}/tasks", static (
                WorkspaceId workspace, Guid id, Choice<AuditTaskStatus>? status, [Description(CursorText)] string? cursor, [Description(LimitText)] int? limit,
                AccessContext access, AuditQueries queries, CancellationToken ct) =>
                queries.ListTasksAsync(access, workspace, id, status?.Value, PageRequest.Create(cursor, limit), ct))
            .WithName("listTasks");
        runs.MapGet("/{id:guid}/tasks/{task:guid}/attempts", static (
                WorkspaceId workspace, Guid id, Guid task, [Description(CursorText)] string? cursor, [Description(LimitText)] int? limit,
                AccessContext access, AuditQueries queries, CancellationToken ct) =>
                queries.ListAttemptsAsync(access, workspace, id, task, PageRequest.Create(cursor, limit), ct))
            .WithName("listAttempts").WithSummary("The newest first.");
        runs.MapGet("/{id:guid}/units", static (
                WorkspaceId workspace, Guid id, Choice<UnitStatus>? status, [Description(FileText)] string? file, [Description(CursorText)] string? cursor, [Description(LimitText)] int? limit,
                AccessContext access, AuditQueries queries, CancellationToken ct) =>
                queries.ListUnitsAsync(access, workspace, id, status?.Value, file, PageRequest.Create(cursor, limit), ct))
            .WithName("listUnits").WithSummary("Units of work and whether they were checked. With file: whether the audit looked at it.");
        runs.MapGet("/{id:guid}/statements", static (
                WorkspaceId workspace, Guid id, Choice<CandidateStatus>? status, [Description(CursorText)] string? cursor, [Description(LimitText)] int? limit,
                AccessContext access, AuditQueries queries, CancellationToken ct) =>
                queries.ListStatementsAsync(access, workspace, id, status?.Value, PageRequest.Create(cursor, limit), ct))
            .WithName("listStatements").WithSummary("What the agents said and what the independent check made of it. Only confirmed statements are findings.");
        runs.MapGet("/{id:guid}/statements/{statement:guid}/evidence", static (
                WorkspaceId workspace, Guid id, Guid statement, AccessContext access, AuditQueries queries, CancellationToken ct) =>
                queries.GetStatementEvidenceAsync(access, workspace, id, statement, ct))
            .WithName("getStatementEvidence").WithSummary("The code the check of a statement has looked at, also when it could not decide.");
        runs.MapGet("/{id:guid}/coverage", static (WorkspaceId workspace, Guid id, AccessContext access, AuditQueries queries, CancellationToken ct) => queries.GetCoverageAsync(access, workspace, id, ct))
            .WithName("getCoverage");
        runs.MapGet("/{id:guid}/context", static (WorkspaceId workspace, Guid id, AccessContext access, AuditQueries queries, CancellationToken ct) => queries.GetContextAsync(access, workspace, id, ct))
            .WithName("getContext").WithSummary("Questions to external sources and where the answers came from.");
        runs.MapGet("/{id:guid}/alerts", static (WorkspaceId workspace, Guid id, AccessContext access, AuditQueries queries, CancellationToken ct) => queries.GetAlertsAsync(access, workspace, id, ct))
            .WithName("getRunAlerts").WithSummary("What the audit did with the results of static analysis tools.");
        runs.MapGet("/{id:guid}/usage", static (WorkspaceId workspace, Guid id, AccessContext access, AuditQueries queries, CancellationToken ct) => queries.GetUsageAsync(access, workspace, id, ct))
            .WithName("getUsage").WithSummary("Calls and tokens as the providers reported them.");
        runs.MapGet("/{id:guid}/executions", static (
                WorkspaceId workspace, Guid id, [Description("Only calls without a usable answer.")] bool? failed, [Description(CursorText)] string? cursor,
                [Description(LimitText)] int? limit, AccessContext access, AuditQueries queries, CancellationToken ct) =>
                queries.ListExecutionsAsync(access, workspace, id, failed ?? false, PageRequest.Create(cursor, limit), ct))
            .WithName("listExecutions").WithSummary("Calls of agents, the oldest first.");
        runs.MapGet("/{id:guid}/executions/{call:guid}/exchange", static (
                WorkspaceId workspace, Guid id, Guid call, AccessContext access, AuditQueries queries, CancellationToken ct) =>
                queries.GetExchangeAsync(access, workspace, id, call, ct))
            .WithName("getExchange").WithSummary("What the agent was asked and what it answered. Only for administrators, and only when the installation keeps it.")
            .ProducesProblem(StatusCodes.Status410Gone);
        runs.MapGet("/{id:guid}/comparison/{baseRun:guid}", static (
                WorkspaceId workspace, Guid id, Guid baseRun, AccessContext access, HistoryQueries queries, CancellationToken ct) =>
                queries.CompareAsync(access, workspace, id, baseRun, ct))
            .WithName("compareRuns").WithSummary("The audit and an earlier one, only over the repositories of both.");
        runs.MapGet("/{id:guid}/comparison/{baseRun:guid}/report", static async (
                WorkspaceId workspace, Guid id, Guid baseRun, AccessContext access, HistoryQueries queries, CancellationToken ct) =>
                TypedResults.File(
                    Encoding.UTF8.GetBytes(Application.Reports.ComparisonReport.Write(await queries.CompareAsync(access, workspace, id, baseRun, ct))),
                    Application.Reports.RunReport.MarkdownMediaType, $"comparison-{baseRun}-{id}.md"))
            .WithName("getComparisonReport").WithSummary("The same as Markdown.").Produces<string>(StatusCodes.Status200OK, Application.Reports.RunReport.MarkdownMediaType);
        runs.MapGet("/{id:guid}/graph", static (
                WorkspaceId workspace, Guid id, [Description("Asks which consumers a change of this repository can reach.")] RepositoryId? changed,
                [Description("1 to 5, 2 by default.")] int? depth, AccessContext access, AuditQueries queries, CancellationToken ct) =>
                queries.GetGraphAsync(access, workspace, id, changed, depth, ct))
            .WithName("getGraph").WithSummary("Links between the repositories of the run.");
        runs.MapGet("/{id:guid}/report", static async (
                WorkspaceId workspace, Guid id, Choice<ReportFormat>? format, AccessContext access, AuditQueries queries, CancellationToken ct) =>
                ToFile(await queries.GetReportAsync(access, workspace, id, format?.Value ?? ReportFormat.Json, ct), $"report-{id}"))
            .WithName("getReport").Produces<Application.Reports.RunReport>(StatusCodes.Status200OK, Application.Reports.RunReport.JsonMediaType);
    }

    private static void MapFindings(RouteGroupBuilder findings)
    {
        findings.MapGet("/", static async (
                WorkspaceId workspace, Choice<FindingStatus>[]? status, Choice<Severity>[]? severity, RepositoryId? repository, string? rule,
                [Description("A part of the title or the rule.")] string? text, [Description("newest by default.")] Choice<FindingSort>? sort,
                [Description("Seen for the first time then or later.")] DateTimeOffset? newSince, [Description("In its current state since then or later.")] DateTimeOffset? changedSince,
                [Description("Confirmed by this run.")] Guid? run, [Description("Whether the current state is the word of a person. false: what nobody has decided about yet.")] bool? decided,
                [Description("An accepted risk or a suppression that ends before then.")] DateTimeOffset? endsBefore, [Description("true: only those with a repair that an administrator can allow now.")] bool? repairWaiting,
                [Description(CursorText)] string? cursor, [Description(LimitText)] int? limit, AccessContext access, AuditQueries queries, Patches patches, CancellationToken ct) =>
                await queries.ListFindingsAsync(
                    access,
                    workspace,
                    new FindingFilter(
                        status?.Select(static item => item.Value).ToList(), severity?.Select(static item => item.Value).ToList(), repository, rule, text,
                        sort?.Value ?? FindingSort.Newest, newSince?.ToUniversalTime(), changedSince?.ToUniversalTime(), run, decided, endsBefore?.ToUniversalTime(),
                        repairWaiting == true ? await patches.ListWaitingAsync(access, workspace, ct) : null),
                    PageRequest.Create(cursor, limit), ct))
            .WithName("listFindings");
        findings.MapGet("/{id:guid}", static (WorkspaceId workspace, Guid id, AccessContext access, AuditQueries queries, CancellationToken ct) => queries.GetFindingAsync(access, workspace, id, ct))
            .WithName("getFinding");
        findings.MapGet("/{id:guid}/evidence", static (WorkspaceId workspace, Guid id, AccessContext access, AuditQueries queries, CancellationToken ct) => queries.GetEvidenceAsync(access, workspace, id, ct))
            .WithName("getEvidence").WithSummary("Lines of source code that prove the finding. Credentials are removed.");
        findings.MapPost("/{id:guid}/triage", static (
                WorkspaceId workspace, Guid id, TriageRequest request, [FromHeader(Name = KeyHeader), Description(KeyText)] string key,
                AccessContext access, FindingCommands commands, CancellationToken ct) =>
                commands.TriageAsync(access, new TriageFinding(key, workspace, id, request.Status, request.Reason, request.ExpectedVersion, request.ExpiresAt), ct))
            .WithName("triageFinding").ProducesConflicts();
        findings.MapPost("/{id:guid}/recheck", static async Task<Accepted<RunReference>> (
                WorkspaceId workspace, Guid id, [FromHeader(Name = KeyHeader), Description(KeyText)] string key, AccessContext access, RunCommands commands, CancellationToken ct) =>
            {
                var run = await commands.RecheckAsync(access, new RecheckFinding(key, workspace, id), ct);
                return TypedResults.Accepted($"/api/v1/workspaces/{workspace}/runs/{run.Id}", run);
            })
            .WithName("recheckFinding").WithSummary("Starts a full audit of the repositories of the finding.").ProducesProblem(StatusCodes.Status429TooManyRequests).ProducesConflicts();
    }

    /// <summary>The content comes from repositories and agents. A browser has to save it and never show it.</summary>
    private static FileContentHttpResult ToFile(ArtifactContent content, string name) => TypedResults.File(
        content.Bytes,
        content.Artifact.MediaType,
        name + content.Artifact.MediaType switch { Application.Reports.RunReport.MarkdownMediaType => ".md", Application.Reports.SarifReport.MediaType => ".sarif", _ => ".json" },
        entityTag: new EntityTagHeaderValue($"\"{content.Artifact.Sha256}\""));

    internal static void ProducesConflicts(this RouteHandlerBuilder endpoint) => endpoint
        .ProducesProblem(StatusCodes.Status409Conflict).ProducesProblem(StatusCodes.Status412PreconditionFailed);
}
