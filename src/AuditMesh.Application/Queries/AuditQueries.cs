using System.Globalization;
using System.Text.Json;
using Levante.AuditMesh.Application.Access;
using Levante.AuditMesh.Application.Agents;
using Levante.AuditMesh.Application.Alerts;
using Levante.AuditMesh.Application.Artifacts;
using Levante.AuditMesh.Application.Findings;
using Levante.AuditMesh.Application.Graph;
using Levante.AuditMesh.Application.Planning;
using Levante.AuditMesh.Application.Reports;
using Levante.AuditMesh.Application.Runs;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Access;
using Levante.AuditMesh.Domain.Agents;
using Levante.AuditMesh.Domain.Findings;
using Levante.AuditMesh.Domain.Runs;
using Levante.AuditMesh.Domain.Workspaces;

namespace Levante.AuditMesh.Application.Queries;

/// <summary>
/// Everything a caller can read, for REST and MCP alike. A run or a finding is shown only to a caller who sees all its repositories:
/// its texts can speak about each of them.
/// </summary>
public sealed class AuditQueries(
    IAuditReader reader, IRunStore runs, IPlanStore plans, IFindingStore findings, ISettingsStore settings, IScheduleStore schedules, GraphReader graph,
    IAlertStore alerts, ArtifactService artifacts, IEnumerable<IAgentProvider> providers, IAgentCallStore calls, AgentOptions agents,
    IScheduleRules rules, RetentionOptions retention, TimeProvider time)
{
    private const int NextMoments = 3;
    private static readonly TimeSpan MissedShown = TimeSpan.FromDays(7);

    private const int MaxPath = 300;

    private const int MaxMatches = 20;

    private static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(5);

    public async Task<IReadOnlyList<WorkspaceSummary>> ListWorkspacesAsync(AccessContext access, CancellationToken ct)
    {
        List<WorkspaceSummary> found = [];
        foreach (var id in access.Grants.Select(static grant => grant.Workspace).Distinct().Where(access.CanSee))
        {
            if (await settings.FindAsync(id, ct) is { } workspace)
            {
                found.Add(new WorkspaceSummary(id, workspace.Repositories.Count(item => access.CanSee(id, item.Id))));
            }
        }

        return found;
    }

    public async Task<WorkspaceView> GetWorkspaceAsync(AccessContext access, WorkspaceId workspace, CancellationToken ct)
    {
        access.Demand(AccessRight.Read, workspace);
        var current = await settings.FindAsync(workspace, ct) ?? throw new ObjectNotFoundException();
        var states = access.VisibleRepositories(workspace) is null
            ? (await schedules.ListAsync(ct)).Where(item => item.Workspace == workspace && (item.Active || item.Origin == ScheduleOrigin.Operator || current.Schedules.Any(known => known.Id == item.Id)))
            : [];
        return new WorkspaceView
        {
            Id = workspace,
            Provider = current.Provider,
            Agents = [new AgentChoice { Provider = current.Provider, Model = current.Model }, .. current.Agents.Alternatives],
            Repositories = [.. current.Repositories.Where(item => access.CanSee(workspace, item.Id)).Select(static item => new RepositoryView(item.Id, item.Branch, item.Profiles, item.Tags))],
            Groups = [.. current.Groups.Where(group => group.Members.All(id => access.CanSee(workspace, id))).Select(static group => new GroupView(group.Id, group.Members))],
            Schedules = [.. states.OrderBy(static item => item.Id, StringComparer.Ordinal).Select(ScheduleView.From)],
        };
    }

    public async Task<SettingsView> GetSettingsAsync(AccessContext access, WorkspaceId workspace, CancellationToken ct)
    {
        access.Demand(AccessRight.Read, workspace);
        var current = await settings.FindAsync(workspace, ct) ?? throw new ObjectNotFoundException();
        return SettingsView.From(current, access, retention);
    }

    public async Task<Page<RunView>> ListRunsAsync(AccessContext access, WorkspaceId workspace, RunFilter filter, PageRequest page, CancellationToken ct)
    {
        access.Demand(AccessRight.Read, workspace, filter.Repository is { } repository ? [repository] : []);
        var found = page.Cut(await reader.ListRunsAsync(workspace, access.VisibleRepositories(workspace), filter, page, ct), static run => run.Id.ToString());
        var results = await reader.CountResultsAsync([.. found.Items.Select(static run => run.Id)], ct);
        return found.Select(run => RunView.From(run) with { Results = results.GetValueOrDefault(run.Id) });
    }

    /// <summary>With the next moments and the last audit. Empty for a caller who is limited to some repositories.</summary>
    public async Task<IReadOnlyList<ScheduleDetails>> ListSchedulesAsync(AccessContext access, WorkspaceId workspace, CancellationToken ct)
    {
        var shown = (await GetWorkspaceAsync(access, workspace, ct)).Schedules;
        var last = shown.Count == 0 ? new Dictionary<string, AuditRun>() : await reader.ListLastScheduledAsync(workspace, ct);
        var missed = shown.Count == 0 ? new Dictionary<string, MissedView>() : await reader.ListMissedAsync(workspace, time.GetUtcNow() - MissedShown, ct);
        return
        [
            .. shown.Select(item => new ScheduleDetails(
                item,
                item is { Active: true, Paused: false } ? rules.ListNext(item.Cron, item.TimeZone, time.GetUtcNow(), NextMoments) : [],
                last.GetValueOrDefault(item.Id) is { } run ? RunView.From(run) : null,
                missed.GetValueOrDefault(item.Id))),
        ];
    }

    public async Task<RunDetails> GetRunAsync(AccessContext access, WorkspaceId workspace, Guid id, CancellationToken ct)
    {
        var run = await FindRunAsync(access, workspace, id, ct);
        var frozen = WorkspaceSettings.FromJson(run.Configuration);
        var (calls, tokens) = await reader.CountExecutionsAsync(id, ct);
        var tasks = await reader.CountTasksAsync(id, ct);
        return new RunDetails(
            RunView.From(run) with { Results = (await reader.CountResultsAsync([id], ct)).GetValueOrDefault(id) },
            [.. (await runs.ListSnapshotsAsync(id, ct)).Select(SnapshotView.From)],
            await reader.ListReportStatesAsync(run, ct),
            new BudgetView(new AgentChoice { Provider = frozen.Provider, Model = frozen.Model }, calls, frozen.Limits.MaxCalls, tokens, frozen.Limits.MaxTokens))
        {
            Stages = CountStages(run, tasks),
            Waiting = await FindWaitAsync(access, run, tasks, ct),
        };
    }

    private static IReadOnlyList<StageView> CountStages(AuditRun run, IReadOnlyList<(RunStage Stage, AuditTaskStatus Status, int Count, DateTimeOffset AvailableAt)> tasks)
    {
        // A run either audits or writes a repair.
        RunStage[] stages = run.Repair is null
            ? [RunStage.Acquire, RunStage.Plan, RunStage.Analyze, RunStage.Verify, RunStage.Reconcile, RunStage.Report]
            : [RunStage.Acquire, RunStage.Repair];
        return
        [
            .. stages.Select(stage => new StageView(
                stage, Count(stage, AuditTaskStatus.Pending), Count(stage, AuditTaskStatus.Leased), Count(stage, AuditTaskStatus.Completed), Count(stage, AuditTaskStatus.Failed),
                Count(stage, AuditTaskStatus.Blocked), Count(stage, AuditTaskStatus.Cancelled))),
        ];

        int Count(RunStage stage, AuditTaskStatus status) => tasks.Where(item => item.Stage == stage && item.Status == status).Sum(static item => item.Count);
    }

    /// <summary>The questions of the queue: is it time, does another audit have a repository, is there a place.</summary>
    private async Task<WaitView?> FindWaitAsync(
        AccessContext access, AuditRun run, IReadOnlyList<(RunStage Stage, AuditTaskStatus Status, int Count, DateTimeOffset AvailableAt)> tasks, CancellationToken ct)
    {
        var pending = tasks.Where(static item => item.Status == AuditTaskStatus.Pending).ToList();
        if (run.CancelRequested || run.Status is not (RunStatus.Queued or RunStatus.Running or RunStatus.Deferred) || pending.Count == 0
            || tasks.Any(static item => item.Status == AuditTaskStatus.Leased))
        {
            return null;
        }

        if (pending.Min(static item => item.AvailableAt) is var until && until > time.GetUtcNow())
        {
            return new WaitView(WaitReason.Time, Until: until);
        }

        return run.Status != RunStatus.Running && await reader.FindRunBeforeAsync(run, ct) is { } other
            ? new WaitView(WaitReason.AnotherRun, other.Repositories.All(id => access.CanSee(run.Workspace, id)) ? other.Id : null)
            : new WaitView(WaitReason.Worker);
    }

    public async Task<Page<TaskView>> ListTasksAsync(
        AccessContext access, WorkspaceId workspace, Guid runId, AuditTaskStatus? status, PageRequest page, CancellationToken ct)
    {
        await FindRunAsync(access, workspace, runId, ct);
        return page.Cut(await reader.ListTasksAsync(runId, status, page, ct), static task => task.Id.ToString())
            .Select(static task => new TaskView(task.Id, task.Stage, task.Key, task.Status, task.Attempts, task.AvailableAt, task.DeferReason, task.Error));
    }

    public async Task<Page<AttemptView>> ListAttemptsAsync(AccessContext access, WorkspaceId workspace, Guid runId, Guid taskId, PageRequest page, CancellationToken ct)
    {
        await FindRunAsync(access, workspace, runId, ct);
        return page.Cut(await reader.ListAttemptsAsync(runId, taskId, page, ct), static item => item.Fencing.ToString(CultureInfo.InvariantCulture))
            .Select(static item => new AttemptView(item.Fencing, item.StartedAt, item.FinishedAt, item.Outcome, item.Error));
    }

    private static void DemandText(string? text, int length)
    {
        if (text is not null && (string.IsNullOrWhiteSpace(text) || text.Length > length || text.Any(char.IsControl)))
        {
            throw new Commands.InvalidCommandException($"The text to look for has 1 to {length} characters.");
        }
    }

    public async Task<Page<UnitView>> ListUnitsAsync(
        AccessContext access, WorkspaceId workspace, Guid runId, UnitStatus? status, string? file, PageRequest page, CancellationToken ct)
    {
        await FindRunAsync(access, workspace, runId, ct);
        DemandText(file, MaxPath);
        var units = await reader.ListUnitsAsync(runId, status, file, page, ct);
        // The question is whether the file was checked at all, and not only by this audit.
        var known = file is null ? null : await reader.ListCheckedByAsync(
            workspace, access.VisibleRepositories(workspace), [.. units.Where(static unit => !HasResult(unit)).Select(static unit => unit.ContentHash).Distinct()], ct);
        return page.Cut(units, static unit => unit.Key).Select(unit => new UnitView(
            unit.Key, unit.Repository, unit.RelatedRepository, unit.Profile, unit.ProfileVersion, unit.Files.Count + unit.RelatedFiles.Count, unit.Bytes, unit.Risk, unit.Status,
            unit.Reason)
        {
            Matches = file is null ? null : [.. unit.Files.Concat(unit.RelatedFiles).Where(path => path.Contains(file, StringComparison.OrdinalIgnoreCase)).Take(MaxMatches)],
            CheckedBy = HasResult(unit) ? null : known?.GetValueOrDefault((unit.Repository, unit.ContentHash)),
        });

        static bool HasResult(AnalysisUnit unit) => unit.Status is UnitStatus.Checked or UnitStatus.Reused;
    }

    /// <summary>What the agents said, also what was not confirmed: a person can decide what a check could not.</summary>
    public async Task<Page<RunStatementView>> ListStatementsAsync(
        AccessContext access, WorkspaceId workspace, Guid runId, CandidateStatus? status, PageRequest page, CancellationToken ct)
    {
        await FindRunAsync(access, workspace, runId, ct);
        return page.Cut(await reader.ListCandidatesAsync(runId, status, page, ct), static item => item.Id.ToString()).Select(RunStatementView.From);
    }

    /// <summary>The code a check has looked at. A person can use it to decide what the check could not.</summary>
    public async Task<EvidenceFile> GetStatementEvidenceAsync(AccessContext access, WorkspaceId workspace, Guid runId, Guid statementId, CancellationToken ct)
    {
        await FindRunAsync(access, workspace, runId, ct);
        var statement = await reader.FindCandidateAsync(runId, statementId, ct);
        return statement?.Artifact is { } artifact ? Read<EvidenceFile>(await artifacts.ReadAsync(access, workspace, artifact, ct)) : throw new ObjectNotFoundException();
    }

    public async Task<CoverageView> GetCoverageAsync(AccessContext access, WorkspaceId workspace, Guid runId, CancellationToken ct)
    {
        return await ReadCoverageAsync(reader, plans, await FindRunAsync(access, workspace, runId, ct), ct);
    }

    public async Task<IReadOnlyList<ContextView>> GetContextAsync(AccessContext access, WorkspaceId workspace, Guid runId, CancellationToken ct)
    {
        await FindRunAsync(access, workspace, runId, ct);
        return [.. (await plans.ListContextAsync(runId, ct)).Select(ContextView.From)];
    }

    public async Task<IReadOnlyList<AlertUseView>> GetAlertsAsync(AccessContext access, WorkspaceId workspace, Guid runId, CancellationToken ct)
    {
        await FindRunAsync(access, workspace, runId, ct);
        return [.. (await alerts.ListUsesAsync(runId, ct)).Select(AlertUseView.From)];
    }

    public async Task<IReadOnlyList<UsageView>> GetUsageAsync(AccessContext access, WorkspaceId workspace, Guid runId, CancellationToken ct)
    {
        await FindRunAsync(access, workspace, runId, ct);
        return Summarize(await reader.ListExecutionsAsync(runId, ct));
    }

    public async Task<Page<ExecutionView>> ListExecutionsAsync(AccessContext access, WorkspaceId workspace, Guid runId, bool failed, PageRequest page, CancellationToken ct)
    {
        await FindRunAsync(access, workspace, runId, ct);
        return page.Cut(await reader.ListExecutionsAsync(runId, failed, page, ct), static item => item.Id.ToString()).Select(ExecutionView.From);
    }

    /// <summary>For administrators who see every repository of the audit.</summary>
    public async Task<ExchangeView> GetExchangeAsync(AccessContext access, WorkspaceId workspace, Guid runId, Guid callId, CancellationToken ct)
    {
        var run = await FindRunAsync(access, workspace, runId, ct);
        access.Demand(AccessRight.Administer, workspace, run.Repositories);
        var address = (await reader.FindExecutionAsync(runId, callId, ct))?.Exchange ?? throw new ObjectNotFoundException();
        var file = await artifacts.ReadExchangeAsync(access, workspace, address, ct);
        var exchange = Read<AgentExchange>(file);
        return new ExchangeView(exchange.Instructions, exchange.Evidence, exchange.Answer, file.Artifact.ExpiresAt);
    }

    public async Task<GraphView> GetGraphAsync(AccessContext access, WorkspaceId workspace, Guid runId, RepositoryId? changed, int? depth, CancellationToken ct)
    {
        if (depth is < 1 or > GraphReader.MaxDepth)
        {
            throw new Commands.InvalidCommandException($"The depth has to be from 1 to {GraphReader.MaxDepth}.");
        }

        var (edges, cycles, impact, later) = await graph.ReadAsync(access, workspace, runId, changed, depth ?? 2, ct);
        return new GraphView(
            [.. edges.Select(LinkView.From)],
            cycles,
            [.. impact.OrderBy(static item => item.Value).ThenBy(static item => item.Key.Value, StringComparer.Ordinal).Select(item => new ImpactView(item.Key, item.Value, later.Contains(item.Key)))]);
    }

    public async Task<ArtifactContent> GetReportAsync(AccessContext access, WorkspaceId workspace, Guid runId, ReportFormat format, CancellationToken ct)
    {
        await FindRunAsync(access, workspace, runId, ct);
        var report = (await reader.ListReportsAsync(runId, ct)).FirstOrDefault(item => item.Format == format) ?? throw new ObjectNotFoundException();
        return await artifacts.ReadAsync(access, workspace, report.Sha256, ct);
    }

    public async Task<Page<FindingView>> ListFindingsAsync(
        AccessContext access, WorkspaceId workspace, FindingFilter filter, PageRequest page, CancellationToken ct)
    {
        access.Demand(AccessRight.Read, workspace, filter.Repository is { } repository ? [repository] : []);
        DemandText(filter.Text, FindingFilter.MaxText);

        var found = page.Cut(
            await reader.ListFindingsAsync(workspace, access.VisibleRepositories(workspace), filter, page, ct),
            item => filter.Sort == FindingSort.Severity ? $"{item.Severity}/{item.Id}" : item.Id.ToString());
        List<Guid> ids = [.. found.Items.Select(static item => item.Id)];
        var details = await findings.ListLastDetailsAsync(ids, ct);
        var decisions = await findings.ListDecisionsAsync(ids, ct);
        return found.Select(item => (details.TryGetValue(item.Id, out var last) ? FindingView.From(item, last) : FindingView.From(item)) with
        {
            Decision = decisions.TryGetValue(item.Id, out var decision) ? DecisionView.From(decision.Event, decision.Before) : null,
        });
    }

    public async Task<FindingDetails> GetFindingAsync(AccessContext access, WorkspaceId workspace, Guid id, CancellationToken ct)
    {
        access.Demand(AccessRight.Read, workspace);
        var finding = await findings.FindAsync(workspace, id, ct) ?? throw new ObjectNotFoundException();
        access.Demand(AccessRight.Read, workspace, finding.Repositories);
        var details = await findings.GetLastDetailsAsync(id, ct);
        var events = await findings.ListEventsAsync(id, ct);
        return new FindingDetails(
            FindingView.From(finding, details) with { Decision = DecisionView.From(events.LastOrDefault(item => item.Version == finding.Version), events.LastOrDefault(item => item.Version < finding.Version)?.Status) },
            StatementView.From(details),
            [
                .. events.Select((item, index) => new FindingEventView(
                    item.Version, item.At, item.Actor, item.Status, item.Reason, item.RunId, item.ExpiresAt, item.Resolution,
                    index == 0 ? null : DecisionView.KindOf(item, events[index - 1].Status))),
            ],
            LastCheckView.From(await findings.FindLastCheckAsync(id, ct)),
            await findings.FindConfirmingRunAsync(id, ct));
    }

    /// <summary>Lines of source without credentials, as the last confirmation saw them.</summary>
    public async Task<EvidenceFile> GetEvidenceAsync(AccessContext access, WorkspaceId workspace, Guid findingId, CancellationToken ct)
    {
        var finding = await GetFindingAsync(access, workspace, findingId, ct);
        return Read<EvidenceFile>(await artifacts.ReadAsync(access, workspace, finding.Statement.Artifact, ct));
    }

    public async Task<RunReport> ReadReportAsync(AccessContext access, WorkspaceId workspace, Guid runId, CancellationToken ct) =>
        Read<RunReport>(await GetReportAsync(access, workspace, runId, ReportFormat.Json, ct));

    /// <summary>A provider that does not answer in time is not available. The reason stays in the log of the server.</summary>
    public async Task<IReadOnlyList<ProviderView>> ListProvidersAsync(AccessContext access, CancellationToken ct)
    {
        var today = access.Role.Allows(AccessRight.ReadSystem) ? await reader.SumProvidersAsync(new DateTimeOffset(time.GetUtcNow().UtcDateTime.Date, TimeSpan.Zero), ct) : null;
        var states = (await calls.ListStatesAsync(ct)).Where(static state => state.Reason is not null).ToDictionary(static state => state.Provider, static state => new ProviderPause(state.Reason!.Value, state.RetryAt));
        // All at once: they share an executor, and when it hangs the page has to wait for it only once.
        List<ProviderView> found = [.. await Task.WhenAll(providers.Select(ProbeAsync))];
        found.AddRange(ProviderCatalog.Ids.Except(found.Select(static item => item.Id)).Select(id => View(id, enabled: false, available: false, null)));
        return today is null ? found : [.. found.Select(item => item with { Today = today.GetValueOrDefault(item.Id) ?? new ProviderDay(0, 0, null, 0) })];

        async Task<ProviderView> ProbeAsync(IAgentProvider provider)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(ProbeTimeout);
            try
            {
                return View(provider.Id, enabled: true, available: true, await provider.ProbeAsync(timeout.Token));
            }
            catch (Exception exception) when (exception is IOException or InvalidOperationException or OperationCanceledException && !ct.IsCancellationRequested)
            {
                return View(provider.Id, enabled: true, available: false, null);
            }
        }

        ProviderView View(string id, bool enabled, bool available, AgentCapabilities? capabilities)
        {
            // Tests can have a provider of their own.
            var traits = ProviderCatalog.Find(id) ?? new ProviderTraits(id, ProviderKind.BuiltIn, []);
            return new ProviderView(id, enabled, available, traits.Kind, traits.Gaps, capabilities, agents.For(id), enabled ? states.GetValueOrDefault(id) : null);
        }
    }

    internal static async Task<CoverageView> ReadCoverageAsync(IAuditReader reader, IPlanStore plans, AuditRun run, CancellationToken ct)
    {
        var runId = run.Id;
        var profiles = await reader.CountUnitsAsync(runId, ct);
        var candidates = await reader.CountCandidatesAsync(runId, ct);
        var context = await plans.ListContextAsync(runId, ct);
        var received = context.Count(static call => call.Status == ContextStatus.Received);
        return new CoverageView
        {
            Units = new UnitCounts(
                profiles.Sum(static item => item.Units.Planned), profiles.Sum(static item => item.Units.Checked), profiles.Sum(static item => item.Units.Reused),
                profiles.Sum(static item => item.Units.Deferred), profiles.Sum(static item => item.Units.Failed)),
            Elsewhere = await reader.CountElsewhereAsync(run, ct),
            Profiles = profiles,
            Candidates = new CandidateCounts(
                By(CandidateStatus.Pending), By(CandidateStatus.Rejected), By(CandidateStatus.Confirmed), By(CandidateStatus.Refuted), By(CandidateStatus.Inconclusive),
                By(CandidateStatus.Gone)),
            Open = await reader.ListOpenUnitsAsync(runId, ct),
            Gaps = [.. (await plans.ListGapsAsync(runId, ct)).Select(static gap => new GapView(gap.Repository, gap.Kind, gap.Reason, gap.Files, gap.Examples))],
            Context = new ContextCounts(received, context.Count - received),
        };

        int By(CandidateStatus status) => candidates.GetValueOrDefault(status);
    }

    /// <summary>Only what the providers reported. There is no price anywhere: a subscription has none per call.</summary>
    internal static IReadOnlyList<UsageView> Summarize(IReadOnlyList<AgentExecution> executions) =>
    [
        .. executions.GroupBy(static item => (item.Provider, item.Model, item.Stage))
            .OrderBy(static group => group.Key.Provider, StringComparer.Ordinal).ThenBy(static group => group.Key.Model, StringComparer.Ordinal).ThenBy(static group => group.Key.Stage)
            .Select(static group => new UsageView
            {
                Provider = group.Key.Provider,
                Model = group.Key.Model,
                Stage = group.Key.Stage,
                Calls = group.Count(),
                FailedCalls = group.Count(static item => item.Failure is not null),
                CallsWithoutUsage = group.Count(static item => item.InputTokens is null || item.OutputTokens is null),
                InputTokens = Sum(group.Select(static item => item.InputTokens)),
                CachedInputTokens = Sum(group.Select(static item => item.CachedInputTokens)),
                OutputTokens = Sum(group.Select(static item => item.OutputTokens)),
                EstimatedTokens = group.Where(static item => item.InputTokens is null || item.OutputTokens is null).Sum(static item => item.CountedTokens),
                Seconds = Math.Round(group.Sum(static item => ((item.FinishedAt ?? item.StartedAt) - item.StartedAt).TotalSeconds), 3),
            }),
    ];

    /// <summary>The sum of nothing is unknown and not zero.</summary>
    private static long? Sum(IEnumerable<long?> values) => values.OfType<long>().Aggregate((long?)null, static (sum, value) => (sum ?? 0) + value);

    private static T Read<T>(ArtifactContent content) => JsonSerializer.Deserialize<T>(content.Bytes, AuditMeshJson.Options) ?? throw new DamagedArtifactException();

    private async Task<AuditRun> FindRunAsync(AccessContext access, WorkspaceId workspace, Guid id, CancellationToken ct)
    {
        access.Demand(AccessRight.Read, workspace);
        var run = await runs.FindAsync(workspace, id, ct) ?? throw new ObjectNotFoundException();
        access.Demand(AccessRight.Read, workspace, run.Repositories);
        return run;
    }
}
