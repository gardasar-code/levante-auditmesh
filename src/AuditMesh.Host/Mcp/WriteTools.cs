using System.Collections.Frozen;
using System.ComponentModel;
using Levante.AuditMesh.Application.Access;
using Levante.AuditMesh.Application.Commands;
using Levante.AuditMesh.Application.Findings;
using Levante.AuditMesh.Application.Runs;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Domain.Access;
using Levante.AuditMesh.Domain.Findings;
using Levante.AuditMesh.Domain.Runs;
using ModelContextProtocol.Server;
using static Levante.AuditMesh.Host.Mcp.McpArguments;

namespace Levante.AuditMesh.Host.Mcp;

/// <summary>
/// Tools that change something (ADR-020). They exist only with Mcp:AllowWriteTools, and a caller needs the tool in their own list and the
/// role for it. The commands are the same as in REST.
/// </summary>
internal static class WriteTools
{
    private const string StartAudit = "start_audit";
    private const string CancelAudit = "cancel_audit";
    private const string RequestReverification = "request_reverification";
    private const string TriageFindingTool = "triage_finding";
    private const string KeyText = "Choose a new value for every intention, for example a UUID, and repeat it when you repeat the call: then it happens once.";
    private const string WorkspaceText = "Id from list_workspaces.";
    private const string FindingText = "Id from list_findings.";

    public static readonly FrozenDictionary<string, (string Command, AccessRight Right)> Commands = new Dictionary<string, (string, AccessRight)>
    {
        [StartAudit] = (StartRun.Name, AccessRight.ManageRuns),
        [CancelAudit] = (CancelRun.Name, AccessRight.ManageRuns),
        [RequestReverification] = (RecheckFinding.Name, AccessRight.ManageRuns),
        [TriageFindingTool] = (TriageFinding.Name, AccessRight.TriageFindings),
    }.ToFrozenDictionary();

    /// <summary>Commands a caller of MCP may run. Never null: a role alone is not enough here.</summary>
    public static IReadOnlySet<string> Grant(McpOptions options, Role role, IReadOnlyList<string> tools) =>
        (options.AllowWriteTools ? tools : []).Select(static tool => Commands[tool]).Where(item => role.Allows(item.Right)).Select(static item => item.Command).ToHashSet();

    /// <summary>A tool the caller cannot use is not shown. The call is checked again by the command.</summary>
    public static bool IsVisible(string tool, AccessContext access) => !Commands.TryGetValue(tool, out var item) || access.MayRun(item.Command);

    [McpServerTool(Name = StartAudit, Title = "Start an audit", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = true, UseStructuredContent = true)]
    [Description("Starts an audit and returns its id at once. It sends source code to the agents of the settings and spends their budget. Read the progress with get_run.")]
    public static Task<RunReference> StartAuditAsync(
        AccessContext access, RunCommands commands, [Description(WorkspaceText)] string workspace,
        [Description("full, incremental or crossRepository.")] RunMode mode, [Description(KeyText)] string idempotencyKey,
        [Description("Ids of repositories. Without them and without a group: the whole workspace.")] string[]? repositories = null,
        [Description("Id of a group of the workspace.")] string? group = null, [Description("A budget below the one in the settings.")] int? maxTokens = null,
        CancellationToken ct = default) =>
        commands.StartAsync(
            access,
            new StartRun
            {
                IdempotencyKey = idempotencyKey,
                Workspace = Workspace(workspace),
                Mode = mode,
                Group = group,
                Repositories = [.. (repositories ?? []).Select(static item => Repository(item)!.Value)],
                MaxTokens = maxTokens,
            },
            ct);

    [McpServerTool(Name = CancelAudit, Title = "Cancel an audit", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Cancels an audit. It cannot be continued, and statements that are not findings yet are not taken over. The next audit analyzes that code again.")]
    public static Task<RunReference> CancelAuditAsync(
        AccessContext access, RunCommands commands, [Description(WorkspaceText)] string workspace, [Description("Id from list_runs.")] string run,
        [Description(KeyText)] string idempotencyKey, CancellationToken ct) =>
        commands.CancelAsync(access, new CancelRun(idempotencyKey, Workspace(workspace), Id(run, "run")), ct);

    [McpServerTool(
        Name = RequestReverification, Title = "Check a finding again", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = true, UseStructuredContent = true)]
    [Description("Starts a full audit of the repositories of a finding, which also looks at the finding again. It costs as much as any full audit.")]
    public static Task<RunReference> RequestReverificationAsync(
        AccessContext access, RunCommands commands, [Description(WorkspaceText)] string workspace, [Description(FindingText)] string finding,
        [Description(KeyText)] string idempotencyKey, CancellationToken ct) =>
        commands.RecheckAsync(access, new RecheckFinding(idempotencyKey, Workspace(workspace), Id(finding, "finding")), ct);

    [McpServerTool(
        Name = TriageFindingTool, Title = "Decide about a finding", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Records a decision of a person: acceptedRisk, falsePositive, suppressed or open. Use it only when the person asked for exactly this decision.")]
    public static Task<FindingState> TriageFindingAsync(
        AccessContext access, FindingCommands commands, [Description(WorkspaceText)] string workspace, [Description(FindingText)] string finding, FindingStatus status,
        [Description("Why, in the words of the person.")] string reason, [Description("version from get_finding.")] long expectedVersion, [Description(KeyText)] string idempotencyKey,
        [Description("End of an accepted risk or of a suppression.")] DateTimeOffset? expiresAt = null, CancellationToken ct = default) =>
        commands.TriageAsync(access, new TriageFinding(idempotencyKey, Workspace(workspace), Id(finding, "finding"), status, reason, expectedVersion, expiresAt), ct);
}
