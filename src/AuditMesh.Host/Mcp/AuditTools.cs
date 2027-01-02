using System.ComponentModel;
using Levante.AuditMesh.Application;
using Levante.AuditMesh.Application.Access;
using Levante.AuditMesh.Application.Agents;
using Levante.AuditMesh.Application.Queries;
using Levante.AuditMesh.Application.Reports;
using Levante.AuditMesh.Domain.Findings;
using Levante.AuditMesh.Domain.Runs;
using ModelContextProtocol.Server;
using static Levante.AuditMesh.Host.Mcp.McpArguments;

namespace Levante.AuditMesh.Host.Mcp;

/// <summary>Tools version 1. The answers are the same types as in REST.</summary>
internal static class AuditTools
{
    private const string WorkspaceText = "Id from list_workspaces.";
    private const string RunText = "Id from list_runs.";
    private const string FindingText = "Id from list_findings.";
    private const string TrustText = "How far to trust one: with reproduced true a test fails because of the defect. With reproduced false nothing was executed, only agents read the code: "
        + "say so, and have a person check the trigger and the assumptions before a repair. A high confidence does not change that, it is the opinion of an agent. ";
    private const string CursorText = "nextCursor of the previous page.";
    private const string LimitText = "1 to 200, 50 by default.";

    // An object is needed as the root of a structured answer.
    internal sealed record WorkspaceList(IReadOnlyList<WorkspaceSummary> Workspaces);

    internal sealed record RepositoryList(IReadOnlyList<RepositoryState> Repositories);

    internal sealed record ScheduleList(IReadOnlyList<ScheduleDetails> Schedules);

    internal sealed record ProviderList(IReadOnlyList<ProviderView> Providers);

    internal sealed record RunOverview(RunView Run, IReadOnlyList<SnapshotView> Snapshots, CoverageView Coverage, IReadOnlyList<UsageView> Usage,
        IReadOnlyList<ContextView> Context, IReadOnlyList<StageView> Stages, WaitView? Waiting, BudgetView Budget);

    [McpServerTool(Name = "get_product_info", Title = "Product info", ReadOnly = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Returns the name and version of this AuditMesh server and the versions of its contracts.")]
    public static ProductInfo GetProductInfo() => ProductInfo.Current;

    [McpServerTool(Name = "list_workspaces", Title = "List workspaces", ReadOnly = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Returns the workspaces you can see. Start here.")]
    public static async Task<WorkspaceList> ListWorkspacesAsync(AccessContext access, AuditQueries queries, CancellationToken ct) =>
        new(await queries.ListWorkspacesAsync(access, ct));

    [McpServerTool(Name = "get_workspace", Title = "Get workspace", ReadOnly = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Returns repositories, groups and schedules of a workspace.")]
    public static Task<WorkspaceView> GetWorkspaceAsync(AccessContext access, AuditQueries queries, [Description(WorkspaceText)] string workspace, CancellationToken ct) =>
        queries.GetWorkspaceAsync(access, Workspace(workspace), ct);

    [McpServerTool(Name = "get_overview", Title = "Get overview", ReadOnly = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Returns the state of a workspace in numbers: findings, changes in a period, audits, coverage and usage. A list with the same filter has as many items.")]
    public static Task<OverviewView> GetOverviewAsync(
        AccessContext access, OverviewQueries queries, [Description(WorkspaceText)] string workspace, [Description("Length of the period, 1 to 365, 30 by default.")] int? days = null,
        CancellationToken ct = default) =>
        queries.GetAsync(access, Workspace(workspace), days, ct);

    [McpServerTool(Name = "list_repositories", Title = "List repositories", ReadOnly = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Returns the repositories of a workspace with their last audit and the number of open findings. Coverage says whether the last audit checked everything it had planned.")]
    public static async Task<RepositoryList> ListRepositoriesAsync(
        AccessContext access, OverviewQueries queries, [Description(WorkspaceText)] string workspace, CancellationToken ct) =>
        new(await queries.ListRepositoriesAsync(access, Workspace(workspace), ct));

    [McpServerTool(Name = "get_repository", Title = "Get repository", ReadOnly = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Returns one repository with its last audit, the checked commit and the number of open findings.")]
    public static Task<RepositoryState> GetRepositoryAsync(
        AccessContext access, OverviewQueries queries, [Description(WorkspaceText)] string workspace, [Description("Id from list_repositories.")] string repository, CancellationToken ct) =>
        queries.GetRepositoryAsync(access, Workspace(workspace), Repository(repository)!.Value, ct);

    [McpServerTool(Name = "list_schedules", Title = "List schedules", ReadOnly = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Returns the schedules of a workspace with their next moments in UTC and the last audit each of them started.")]
    public static async Task<ScheduleList> ListSchedulesAsync(
        AccessContext access, AuditQueries queries, [Description(WorkspaceText)] string workspace, CancellationToken ct) =>
        new(await queries.ListSchedulesAsync(access, Workspace(workspace), ct));

    [McpServerTool(Name = "list_runs", Title = "List audit runs", ReadOnly = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Returns audit runs, the newest first.")]
    public static Task<Page<RunView>> ListRunsAsync(
        AccessContext access, AuditQueries queries, [Description(WorkspaceText)] string workspace, RunStatus? status = null, string? repository = null,
        [Description("Created then or later.")] DateTimeOffset? since = null, [Description(CursorText)] string? cursor = null, [Description(LimitText)] int? limit = null, CancellationToken ct = default) =>
        queries.ListRunsAsync(access, Workspace(workspace), new RunFilter(status, Repository(repository), since?.ToUniversalTime()), PageRequest.Create(cursor, limit), ct);

    [McpServerTool(Name = "get_run", Title = "Get audit run", ReadOnly = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Returns the state of a run, its exact commits, what was checked and what was not, the usage the providers reported, the budget, what external sources were asked, how far every stage is, and what a waiting run waits for.")]
    public static async Task<RunOverview> GetRunAsync(
        AccessContext access, AuditQueries queries, [Description(WorkspaceText)] string workspace, [Description(RunText)] string run, CancellationToken ct)
    {
        var (scope, id) = (Workspace(workspace), Id(run, "run"));
        var details = await queries.GetRunAsync(access, scope, id, ct);
        return new RunOverview(
            details.Run, details.Snapshots, await queries.GetCoverageAsync(access, scope, id, ct), await queries.GetUsageAsync(access, scope, id, ct),
            await queries.GetContextAsync(access, scope, id, ct), details.Stages, details.Waiting, details.Budget);
    }

    [McpServerTool(Name = "get_coverage", Title = "Get coverage", ReadOnly = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Returns how many units of code a run checked and how many it did not, with a number for every reason, and the files and external sources that are missing. Answers what was not checked in one call. "
        + "To check deferred units start another audit, which takes them first, or let an operator raise the limit named in the reason in the settings of the workspace.")]
    public static Task<CoverageView> GetCoverageAsync(
        AccessContext access, AuditQueries queries, [Description(WorkspaceText)] string workspace, [Description(RunText)] string run, CancellationToken ct) =>
        queries.GetCoverageAsync(access, Workspace(workspace), Id(run, "run"), ct);

    [McpServerTool(Name = "list_units", Title = "List units of work", ReadOnly = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Returns the single units of work of a run in pages, with status deferred or failed those that were not checked. With file: whether that file was checked. For numbers and reasons call get_coverage instead.")]
    public static Task<Page<UnitView>> ListUnitsAsync(
        AccessContext access, AuditQueries queries, [Description(WorkspaceText)] string workspace, [Description(RunText)] string run, UnitStatus? status = null,
        [Description("A part of the path of a file. No unit: the file was excluded, or the commit does not have it.")] string? file = null,
        [Description(CursorText)] string? cursor = null, [Description(LimitText)] int? limit = null, CancellationToken ct = default) =>
        queries.ListUnitsAsync(access, Workspace(workspace), Id(run, "run"), status, file, PageRequest.Create(cursor, limit), ct);

    [McpServerTool(Name = "list_statements", Title = "List statements of a run", ReadOnly = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Returns what the agents said in a run and what the independent check made of it. Only confirmed statements are findings. "
        + "With status inconclusive: what nobody could decide, with the reason and what would settle it.")]
    public static Task<Page<RunStatementView>> ListStatementsAsync(
        AccessContext access, AuditQueries queries, [Description(WorkspaceText)] string workspace, [Description(RunText)] string run, CandidateStatus? status = null,
        [Description(CursorText)] string? cursor = null, [Description(LimitText)] int? limit = null, CancellationToken ct = default) =>
        queries.ListStatementsAsync(access, Workspace(workspace), Id(run, "run"), status, PageRequest.Create(cursor, limit), ct);

    [McpServerTool(Name = "get_run_report", Title = "Get run report", ReadOnly = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Returns the report of a finished run: findings, coverage, links and hashes of the evidence. It does not change with later decisions.")]
    public static Task<RunReport> GetRunReportAsync(
        AccessContext access, AuditQueries queries, [Description(WorkspaceText)] string workspace, [Description(RunText)] string run, CancellationToken ct) =>
        queries.ReadReportAsync(access, Workspace(workspace), Id(run, "run"), ct);

    [McpServerTool(Name = "get_dependency_graph", Title = "Get dependency graph", ReadOnly = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Returns links between the repositories of a run: packages and HTTP routes, with versions, commits and what is unknown. "
        + "With changed: also the consumers a change of that repository can reach. That is a hint where to look and not a defect.")]
    public static Task<GraphView> GetDependencyGraphAsync(
        AccessContext access, AuditQueries queries, [Description(WorkspaceText)] string workspace, [Description(RunText)] string run,
        [Description("Id of the repository that changes.")] string? changed = null, [Description("1 to 5 links, 2 by default.")] int? depth = null, CancellationToken ct = default) =>
        queries.GetGraphAsync(access, Workspace(workspace), Id(run, "run"), Repository(changed), depth, ct);

    [McpServerTool(Name = "compare_runs", Title = "Compare two audits", ReadOnly = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Returns what changed from an earlier run to a later one over the repositories of both: findings whose state differs (findings), findings that were open both times (remaining), "
        + "units that were checked, and links. A repaired finding is in findings with resolved as its state after and the resolution codeChanged or codeGone; onlyInBase and onlyInRun are repositories, not findings. "
        + "Both runs have to be finished.")]
    public static Task<RunComparison> CompareRunsAsync(
        AccessContext access, HistoryQueries queries, [Description(WorkspaceText)] string workspace, [Description("The later run, an id from list_runs.")] string run,
        [Description("The earlier run, an id from list_runs.")] string baseRun, CancellationToken ct) =>
        queries.CompareAsync(access, Workspace(workspace), Id(run, "run"), Id(baseRun, "baseRun"), ct);

    [McpServerTool(Name = "list_findings", Title = "List findings", ReadOnly = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Returns confirmed defects, also those that are resolved or were judged by a person. " + TrustText + "To see what changed between two runs call compare_runs: a finding that a run did not look at again is not repaired. Resolved with the resolution sameCode means that nobody repaired anything: a later check refuted the defect.")]
    public static Task<Page<FindingView>> ListFindingsAsync(
        AccessContext access, AuditQueries queries, [Description(WorkspaceText)] string workspace,
        FindingStatus[]? status = null, Severity[]? severity = null, string? repository = null, [Description("For example security.injection.")] string? rule = null,
        [Description("A part of the title or the rule.")] string? text = null, FindingSort sort = FindingSort.Newest,
        [Description("Seen for the first time then or later.")] DateTimeOffset? newSince = null,
        [Description("In its current state since then or later.")] DateTimeOffset? changedSince = null,
        [Description("Id of a run: only findings it confirmed.")] string? run = null,
        [Description("Whether the current state is the word of a person. false: what nobody has decided about yet.")] bool? decided = null,
        [Description("An accepted risk or a suppression that ends before then.")] DateTimeOffset? endsBefore = null,
        [Description(CursorText)] string? cursor = null, [Description(LimitText)] int? limit = null, CancellationToken ct = default) =>
        queries.ListFindingsAsync(
            access, Workspace(workspace), new FindingFilter(status, severity, Repository(repository), rule, text, sort, newSince?.ToUniversalTime(), changedSince?.ToUniversalTime(), run is null ? null : Id(run, "run"), decided, endsBefore?.ToUniversalTime()),
            PageRequest.Create(cursor, limit), ct);

    [McpServerTool(Name = "get_finding", Title = "Get finding", ReadOnly = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Returns a finding with cause, trigger, impact, assumptions, the reasoning of the check, exact places and its history. lastCheck says how the last check ended when it did not confirm the defect; an inconclusive one leaves the finding open. " + TrustText)]
    public static Task<FindingDetails> GetFindingAsync(
        AccessContext access, AuditQueries queries, [Description(WorkspaceText)] string workspace, [Description(FindingText)] string finding, CancellationToken ct) =>
        queries.GetFindingAsync(access, Workspace(workspace), Id(finding, "finding"), ct);

    [McpServerTool(Name = "get_finding_evidence", Title = "Get finding evidence", ReadOnly = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Returns the lines of source code that prove a finding, as they were at the checked commit. around has the same lines with their neighbors, which prove nothing. Credentials are removed.")]
    public static Task<EvidenceFile> GetFindingEvidenceAsync(
        AccessContext access, AuditQueries queries, [Description(WorkspaceText)] string workspace, [Description(FindingText)] string finding, CancellationToken ct) =>
        queries.GetEvidenceAsync(access, Workspace(workspace), Id(finding, "finding"), ct);

    [McpServerTool(Name = "get_provider_status", Title = "Get provider status", ReadOnly = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Says which agents of the audit can be called. It names no accounts.")]
    public static async Task<ProviderList> GetProviderStatusAsync(AccessContext access, AuditQueries queries, CancellationToken ct) =>
        new(await queries.ListProvidersAsync(access, ct));
}
