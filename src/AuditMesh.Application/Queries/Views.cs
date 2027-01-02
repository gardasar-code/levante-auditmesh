using System.Diagnostics;
using System.Text.Json;
using Levante.AuditMesh.Application.Agents;
using Levante.AuditMesh.Application.Reproduction;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Agents;
using Levante.AuditMesh.Domain.Alerts;
using Levante.AuditMesh.Domain.Findings;
using Levante.AuditMesh.Domain.Graph;
using Levante.AuditMesh.Domain.Runs;
using Levante.AuditMesh.Domain.Workspaces;

namespace Levante.AuditMesh.Application.Queries;

// The public contract of version 1, the same for REST and MCP. Paths and addresses of sources, settings and texts of errors from
// outside are not a part of it.

public sealed record WorkspaceSummary(WorkspaceId Id, int Repositories);

public sealed record WorkspaceView
{
    public required WorkspaceId Id { get; init; }

    public required string Provider { get; init; }

    /// <summary>What a request for a run can name. The first one is used when it names none.</summary>
    public required IReadOnlyList<AgentChoice> Agents { get; init; }

    public required IReadOnlyList<RepositoryView> Repositories { get; init; }

    public required IReadOnlyList<GroupView> Groups { get; init; }

    /// <summary>Empty for a caller who is limited to some repositories.</summary>
    public required IReadOnlyList<ScheduleView> Schedules { get; init; }
}

public sealed record RepositoryView(RepositoryId Id, string Branch, IReadOnlyList<string> Profiles, IReadOnlyList<string> Tags);

public sealed record GroupView(string Id, IReadOnlyList<RepositoryId> Members);

public sealed record ScheduleView(
    string Id, ScheduleOrigin Origin, string Cron, string TimeZone, RunMode Mode, string? Group, IReadOnlyList<RepositoryId> Repositories, bool Active, bool Paused, long Version)
{
    public static ScheduleView From(Schedule schedule) => new(
        schedule.Id, schedule.Origin, schedule.Cron, schedule.TimeZone, schedule.Mode, schedule.Group, schedule.Repositories, schedule.Active, schedule.Paused, schedule.Version);
}

/// <param name="Schedule">The schedule.</param>
/// <param name="Next">The next moments in UTC. Empty while it is paused or not active.</param>
/// <param name="Last">The last audit it has started.</param>
/// <param name="Missed">Moments of the last seven days without an audit of their own. Null: none is known.</param>
public sealed record ScheduleDetails(ScheduleView Schedule, IReadOnlyList<DateTimeOffset> Next, RunView? Last, MissedView? Missed = null);

/// <param name="Count">How many moments passed.</param>
/// <param name="Last">The newest of them, in UTC.</param>
/// <param name="Reason">Why there was no audit.</param>
public sealed record MissedView(int Count, DateTimeOffset Last, MissedReason Reason);

public sealed record RunView
{
    public required Guid Id { get; init; }

    public required WorkspaceId Workspace { get; init; }

    public required IReadOnlyList<RepositoryId> Repositories { get; init; }

    public required RunMode Mode { get; init; }

    public required RunTrigger Trigger { get; init; }

    public required string? ScheduleId { get; init; }

    public required string RequestedBy { get; init; }

    /// <summary>Number of the pull or merge request. The results of such a run are in its report and change no findings.</summary>
    public required int? Proposal { get; init; }

    /// <summary>Id of the patch such a run writes. It audits nothing and has no report.</summary>
    public required Guid? Repair { get; init; }

    public required RunStatus Status { get; init; }

    /// <summary>Why it waits, failed or is not complete.</summary>
    public required string? StatusReason { get; init; }

    public required bool CancelRequested { get; init; }

    /// <summary>Who stopped it. Null: nobody, or it was not recorded yet.</summary>
    public required string? CancelledBy { get; init; }

    public required DateTimeOffset CreatedAt { get; init; }

    public required DateTimeOffset? StartedAt { get; init; }

    public required DateTimeOffset? FinishedAt { get; init; }

    /// <summary>The trace of the audit in the telemetry of the installation. Null when it was not recorded.</summary>
    public required string? TraceId { get; init; }

    /// <summary>Null while nothing is planned, and where a run is only mentioned.</summary>
    public RunResults? Results { get; init; }

    public static RunView From(AuditRun run) => new()
    {
        Id = run.Id,
        Workspace = run.Workspace,
        Repositories = run.Repositories,
        Mode = run.Mode,
        Trigger = run.Trigger,
        ScheduleId = run.ScheduleId,
        RequestedBy = run.RequestedBy,
        Proposal = run.Proposal,
        Repair = run.Repair,
        Status = run.Status,
        StatusReason = run.StatusReason,
        CancelRequested = run.CancelRequested,
        CancelledBy = run.CancelledBy,
        CreatedAt = run.CreatedAt,
        StartedAt = run.StartedAt,
        FinishedAt = run.FinishedAt,
        TraceId = ActivityContext.TryParse(run.TraceParent, null, out var trace) && trace.TraceFlags.HasFlag(ActivityTraceFlags.Recorded) ? trace.TraceId.ToHexString() : null,
    };
}

/// <summary>What a run has checked and found so far.</summary>
/// <param name="Checked">Units with a result, also those that have not changed since an earlier check.</param>
/// <param name="Units">All units of the plan.</param>
/// <param name="Findings">Findings the run confirmed. Null for the audit of a proposed change: its results are only in the report.</param>
public sealed record RunResults(int Checked, int Units, int? Findings);

public sealed record RunDetails(RunView Run, IReadOnlyList<SnapshotView> Snapshots, IReadOnlyList<ReportView> Reports, BudgetView Budget)
{
    /// <summary>In the order of the work. A stage without tasks has not begun. Later stages get their tasks from the earlier ones.</summary>
    public required IReadOnlyList<StageView> Stages { get; init; }

    /// <summary>Null: something is being done, or nothing will go on by itself.</summary>
    public WaitView? Waiting { get; init; }
}

/// <param name="Stage">The stage.</param>
/// <param name="Pending">Tasks that were not started or wait for another attempt.</param>
/// <param name="Running">Tasks a worker has.</param>
/// <param name="Completed">Tasks with a result.</param>
/// <param name="Failed">Tasks without one.</param>
/// <param name="Blocked">Tasks that need an operator.</param>
/// <param name="Cancelled">Tasks that were given up with the run.</param>
public sealed record StageView(RunStage Stage, int Pending, int Running, int Completed, int Failed, int Blocked, int Cancelled);

public enum WaitReason
{
    /// <summary>Another audit of one of the repositories is running.</summary>
    AnotherRun,

    /// <summary>A moment: a limit of a provider ends, or a failed task is tried again.</summary>
    Time,

    /// <summary>The work could start, and every worker is busy or none is there.</summary>
    Worker,
}

/// <param name="Reason">What has to happen first.</param>
/// <param name="Run">The other audit. Null also when the caller may not see it.</param>
/// <param name="Until">The moment.</param>
public sealed record WaitView(WaitReason Reason, Guid? Run = null, DateTimeOffset? Until = null);

/// <summary>The budget the run started with and what it has used of it.</summary>
/// <param name="Agent">Who analyzes, unless a profile has its own agent.</param>
/// <param name="Calls">Calls of agents, also failed ones.</param>
/// <param name="MaxCalls">Limit of the calls.</param>
/// <param name="CountedTokens">Reported tokens, and an upper estimate for calls without a report.</param>
/// <param name="MaxTokens">Limit of the tokens.</param>
public sealed record BudgetView(AgentChoice Agent, int Calls, int MaxCalls, long CountedTokens, long MaxTokens);

/// <param name="Repository">The repository.</param>
/// <param name="Ref">Branch.</param>
/// <param name="Commit">The commit that was looked at.</param>
/// <param name="Baseline">The commit an incremental run is compared with.</param>
/// <param name="FullReason">Why everything is checked although an incremental run was asked for.</param>
public sealed record SnapshotView(RepositoryId Repository, string Ref, CommitSha Commit, CommitSha? Baseline, string? FullReason)
{
    public static SnapshotView From(RunSnapshot row) => new(row.Repository, row.Ref, row.Commit, row.Baseline, row.FullReason);
}

/// <param name="Format">Format of the file.</param>
/// <param name="Sha256">Its address.</param>
/// <param name="ExpiresAt">Until when it is kept at least.</param>
/// <param name="Removed">Its time is over and the file is gone. The numbers of the audit stay.</param>
public sealed record ReportView(ReportFormat Format, string Sha256, DateTimeOffset ExpiresAt, bool Removed);

public sealed record TaskView(Guid Id, RunStage Stage, string Key, AuditTaskStatus Status, int Attempts, DateTimeOffset AvailableAt, string? DeferReason, string? Error);

/// <param name="Number">Grows with every attempt of the task.</param>
/// <param name="StartedAt">When a worker took the task.</param>
/// <param name="FinishedAt">Null while it works and when the worker disappeared.</param>
/// <param name="Outcome">The state of the task afterwards.</param>
/// <param name="Error">Why it did not end.</param>
public sealed record AttemptView(long Number, DateTimeOffset StartedAt, DateTimeOffset? FinishedAt, AuditTaskStatus? Outcome, string? Error);

public sealed record UnitView(
    string Key, RepositoryId Repository, RepositoryId? RelatedRepository, string Profile, int ProfileVersion, int Files, long Bytes, int Risk, UnitStatus Status, string? Reason)
{
    /// <summary>Only when a file was looked for: the files of the unit that match, at most 20.</summary>
    public IReadOnlyList<string>? Matches { get; init; }

    /// <summary>Only when a file was looked for and the unit has no result here: the last audit that checked the same content.</summary>
    public CheckedByView? CheckedBy { get; init; }
}

/// <param name="RunId">The audit.</param>
/// <param name="FinishedAt">When it ended.</param>
public sealed record CheckedByView(Guid RunId, DateTimeOffset? FinishedAt);

/// <summary>What was looked at and what was not.</summary>
public sealed record CoverageView
{
    public required UnitCounts Units { get; init; }

    /// <summary>Deferred or failed units whose same content another audit checked. Nobody has to look at them again.</summary>
    public int Elsewhere { get; init; }

    /// <summary>What was looked for, in the order of the names. A point of view that is not here was not taken.</summary>
    public IReadOnlyList<ProfileCoverage> Profiles { get; init; } = [];

    public required CandidateCounts Candidates { get; init; }

    /// <summary>Units without a result by reason, the most frequent first. At most 50 reasons.</summary>
    public IReadOnlyList<OpenUnitsView> Open { get; init; } = [];

    public required IReadOnlyList<GapView> Gaps { get; init; }

    /// <summary>Questions to external sources. What is missing was not taken into account.</summary>
    public required ContextCounts Context { get; init; }
}

public sealed record ContextCounts(int Received, int Missing);

/// <summary>A question to an external source and where the answer came from.</summary>
public sealed record ContextView
{
    public required string Server { get; init; }

    public required string Capability { get; init; }

    /// <summary>The approved version of the capability.</summary>
    public required string Digest { get; init; }

    public required IReadOnlyDictionary<string, string> Arguments { get; init; }

    /// <summary>Keys of the units that saw the answer.</summary>
    public required IReadOnlyList<string> Units { get; init; }

    public required ContextStatus Status { get; init; }

    public required string? Reason { get; init; }

    public required string? ServerVersion { get; init; }

    public required DateTimeOffset RequestedAt { get; init; }

    public required int DurationMs { get; init; }

    /// <summary>Hash of the stored answer.</summary>
    public required string? Artifact { get; init; }

    internal static ContextView From(ContextCall call) => new()
    {
        Server = call.Server,
        Capability = call.Capability,
        Digest = call.Digest,
        Arguments = JsonSerializer.Deserialize<Dictionary<string, string>>(call.Arguments, AuditMeshJson.Options)!,
        Units = call.Units,
        Status = call.Status,
        Reason = call.Reason,
        ServerVersion = call.ServerVersion,
        RequestedAt = call.RequestedAt,
        DurationMs = call.DurationMs,
        Artifact = call.Sha256,
    };
}

/// <summary>What a run did with the results of one static analysis tool.</summary>
public sealed record AlertUseView
{
    public required RepositoryId Repository { get; init; }

    public required string Source { get; init; }

    public required string Tool { get; init; }

    public required string? ToolVersion { get; init; }

    /// <summary>The commit the tool has looked at. Null: nothing was uploaded.</summary>
    public required CommitSha? Commit { get; init; }

    /// <summary>Alerts the agents saw.</summary>
    public required int Current { get; init; }

    /// <summary>Their file has changed since.</summary>
    public required int Stale { get; init; }

    /// <summary>In files that are not analyzed.</summary>
    public required int Outside { get; init; }

    /// <summary>Said by another source too.</summary>
    public required int Duplicates { get; init; }

    /// <summary>
    /// Current ones at the place of a finding of the run. The others are neither confirmed nor refuted. Null until the run has ended.
    /// </summary>
    public required int? Matched { get; init; }

    public required string? Reason { get; init; }

    internal static AlertUseView From(AlertUse use) => new()
    {
        Repository = use.Repository,
        Source = use.Source,
        Tool = use.Tool,
        ToolVersion = use.ToolVersion,
        Commit = use.Commit,
        Current = use.Current,
        Stale = use.Stale,
        Outside = use.Outside,
        Duplicates = use.Duplicates,
        Matched = use.Matched,
        Reason = use.Reason,
    };
}

public sealed record UnitCounts(int Planned, int Checked, int Reused, int Deferred, int Failed)
{
    public static UnitCounts From(IReadOnlyDictionary<UnitStatus, int> counts) => new(
        counts.GetValueOrDefault(UnitStatus.Planned), counts.GetValueOrDefault(UnitStatus.Checked), counts.GetValueOrDefault(UnitStatus.Reused),
        counts.GetValueOrDefault(UnitStatus.Deferred), counts.GetValueOrDefault(UnitStatus.Failed));
}

/// <param name="Profile">Id of the point of view.</param>
/// <param name="Units">Its units.</param>
public sealed record ProfileCoverage(string Profile, UnitCounts Units);

/// <param name="Status">Deferred or failed.</param>
/// <param name="Reason">Why there is no result.</param>
/// <param name="Units">How many units.</param>
/// <param name="Example">Key of the first one.</param>
public sealed record OpenUnitsView(UnitStatus Status, string? Reason, int Units, string Example);

/// <summary>Statements of the agents by the result of their check. Only confirmed ones become findings.</summary>
public sealed record CandidateCounts(int Pending, int Rejected, int Confirmed, int Refuted, int Inconclusive, int Gone);

public sealed record GapView(RepositoryId Repository, GapKind Kind, string Reason, int Files, IReadOnlyList<string> Examples);

/// <summary>One call of an agent.</summary>
public sealed record ExecutionView
{
    public required Guid Id { get; init; }

    public required RunStage Stage { get; init; }

    /// <summary>Key of the task the call belongs to.</summary>
    public required string Task { get; init; }

    public required string Provider { get; init; }

    /// <summary>The model that answered, otherwise the one that was asked for. Null: nobody named one.</summary>
    public required string? Model { get; init; }

    public required string Prompt { get; init; }

    public required int PromptVersion { get; init; }

    public required DateTimeOffset StartedAt { get; init; }

    /// <summary>Null while it runs and when the worker disappeared.</summary>
    public required DateTimeOffset? FinishedAt { get; init; }

    public required AgentFailureKind? Failure { get; init; }

    /// <summary>Null: the provider did not report it.</summary>
    public required long? InputTokens { get; init; }

    public required long? OutputTokens { get; init; }

    /// <summary>The question and the answer were kept for administrators. Their time can be over.</summary>
    public required bool Kept { get; init; }

    public static ExecutionView From(AgentExecution row) => new()
    {
        Id = row.Id,
        Stage = row.Stage,
        Task = row.TaskKey,
        Provider = row.Provider,
        Model = row.Model ?? row.RequestedModel,
        Prompt = row.Prompt,
        PromptVersion = row.PromptVersion,
        StartedAt = row.StartedAt,
        FinishedAt = row.FinishedAt,
        Failure = row.Failure,
        InputTokens = row.InputTokens,
        OutputTokens = row.OutputTokens,
        Kept = row.Exchange is not null,
    };
}

/// <summary>What one call sent to the agent and what came back. Values that look like credentials are removed. Nobody has checked the answer.</summary>
/// <param name="Instructions">Written by AuditMesh.</param>
/// <param name="Evidence">The part of the question with texts of the audited repositories.</param>
/// <param name="Answer">As it came, also when it could not be used. Null: there was none.</param>
/// <param name="ExpiresAt">When the file is removed.</param>
public sealed record ExchangeView(string Instructions, string Evidence, string? Answer, DateTimeOffset ExpiresAt);

/// <summary>Calls of one model in one stage. A number of tokens is null when the provider did not report it for any of the calls.</summary>
public sealed record UsageView
{
    public required string Provider { get; init; }

    public required string? Model { get; init; }

    public required RunStage Stage { get; init; }

    public required int Calls { get; init; }

    public required int FailedCalls { get; init; }

    /// <summary>Calls without a complete report, also calls that run now. The sums of tokens miss what they used.</summary>
    public required int CallsWithoutUsage { get; init; }

    public required long? InputTokens { get; init; }

    public required long? CachedInputTokens { get; init; }

    public required long? OutputTokens { get; init; }

    /// <summary>What the limits count for calls without a complete report. An upper estimate, not usage.</summary>
    public required long EstimatedTokens { get; init; }

    public required double Seconds { get; init; }
}

public sealed record FindingView
{
    public required Guid Id { get; init; }

    public required IReadOnlyList<RepositoryId> Repositories { get; init; }

    public required string Rule { get; init; }

    public required string Title { get; init; }

    public required Severity Severity { get; init; }

    /// <summary>How strong the check found the evidence. It is not a probability.</summary>
    public required Confidence Confidence { get; init; }

    /// <summary>True: a test fails because of the defect. False: an agent found it in the source and an independent check agreed. Null: not looked up here.</summary>
    public bool? Reproduced { get; init; }

    /// <summary>What the agent took for granted without a proof. Null: not looked up here.</summary>
    public int? Assumptions { get; init; }

    /// <summary>Where the evidence of the last check is, in the order the agent named the places. Null: not looked up here.</summary>
    public IReadOnlyList<PlaceView>? Places { get; init; }

    public required FindingStatus Status { get; init; }

    /// <summary>
    /// Only of a resolved finding. <c>sameCode</c>: nobody repaired it, a later check refuted it. Null: nobody could compare the code.
    /// </summary>
    public Resolution? Resolution { get; init; }

    public required DateTimeOffset FirstObservedAt { get; init; }

    public required DateTimeOffset LastObservedAt { get; init; }

    public required DateTimeOffset LastVerifiedAt { get; init; }

    public required DateTimeOffset? ExpiresAt { get; init; }

    /// <summary>Who decided about the current state. Null: nobody, or not looked up here. With <c>open</c> the person agrees that it is a defect.</summary>
    public DecisionView? Decision { get; init; }

    /// <summary>Has to be sent back with a decision.</summary>
    public required long Version { get; init; }

    public static FindingView From(Finding row) => new()
    {
        Id = row.Id,
        Repositories = row.Repositories,
        Rule = row.Rule,
        Title = row.Title,
        Severity = row.Severity,
        Confidence = row.Confidence,
        Status = row.Status,
        Resolution = row.Resolution,
        FirstObservedAt = row.FirstObservedAt,
        LastObservedAt = row.LastObservedAt,
        LastVerifiedAt = row.LastVerifiedAt,
        ExpiresAt = row.ExpiresAt,
        Version = row.Version,
    };

    public static FindingView From(Finding row, Findings.OccurrenceDetails details) => From(row) with
    {
        Reproduced = details.Verification.Test?.Outcome == Reproduction.TestOutcome.Reproduced,
        Assumptions = details.Statement.Assumptions.Count,
        Places = [.. details.Anchors.Select(static item => new PlaceView(item.Repository, item.Path, item.StartLine)).Distinct()],
    };
}

public sealed record PlaceView(RepositoryId Repository, string Path, int Line);

/// <param name="Actor">The person, or the program a person allowed it.</param>
/// <param name="At">When.</param>
/// <param name="Kind">What was decided. The state alone does not say it: an open finding was confirmed by a person or opened again.</param>
public sealed record DecisionView(string Actor, DateTimeOffset At, DecisionKind Kind)
{
    /// <param name="change">The last change of the finding.</param>
    /// <param name="before">The state before it.</param>
    public static DecisionView? From(FindingEvent? change, FindingStatus? before) => KindOf(change, before) is { } kind ? new DecisionView(change!.Actor, change.At, kind) : null;

    /// <summary>Null: an audit has changed it, or the end of an earlier decision.</summary>
    public static DecisionKind? KindOf(FindingEvent? change, FindingStatus? before) => change is not { RunId: null } ? null : change.Status switch
    {
        FindingStatus.AcceptedRisk => DecisionKind.AcceptedRisk,
        FindingStatus.FalsePositive => DecisionKind.FalsePositive,
        FindingStatus.Suppressed => DecisionKind.Suppressed,
        _ => before is FindingStatus.Open or FindingStatus.Regressed ? DecisionKind.Defect : DecisionKind.Reopened,
    };
}

public enum DecisionKind
{
    /// <summary>A person agrees that it is a defect and has to be repaired.</summary>
    Defect,

    /// <summary>An earlier state no longer holds.</summary>
    Reopened,
    AcceptedRisk,
    FalsePositive,
    Suppressed,
}

/// <summary>What the last run that confirmed the finding saw.</summary>
public sealed record StatementView
{
    public required string RootCause { get; init; }

    public required string Expected { get; init; }

    public required string Observed { get; init; }

    public required string Trigger { get; init; }

    public required string Impact { get; init; }

    public required IReadOnlyList<string> Assumptions { get; init; }

    public required IReadOnlyList<string> CounterEvidence { get; init; }

    public required string? RecommendedVerification { get; init; }

    /// <summary>Reasoning of the independent check.</summary>
    public required string Check { get; init; }

    public required IReadOnlyList<EvidenceAnchor> Places { get; init; }

    /// <summary>SHA-256 of the evidence file, readable as an artifact.</summary>
    public required string Artifact { get; init; }

    /// <summary>Null: no test was tried, the defect is shown by the source only.</summary>
    public required TestDetails? Test { get; init; }

    public static StatementView From(Findings.OccurrenceDetails details) => new()
    {
        RootCause = details.Statement.RootCause,
        Expected = details.Statement.Expected,
        Observed = details.Statement.Observed,
        Trigger = details.Statement.Trigger,
        Impact = details.Statement.Impact,
        Assumptions = details.Statement.Assumptions,
        CounterEvidence = details.Statement.CounterEvidence,
        RecommendedVerification = details.Statement.RecommendedVerification,
        Check = details.Verification.Reasoning,
        Places = details.Anchors,
        Artifact = details.Artifact,
        Test = details.Verification.Test,
    };
}

/// <summary>A statement of an agent in a run and what the independent check said about it. Only a confirmed one is a finding.</summary>
public sealed record RunStatementView
{
    public required Guid Id { get; init; }

    public required CandidateStatus Status { get; init; }

    /// <summary>The unit it was made about, or <c>finding/id</c> when a known finding was checked again.</summary>
    public required string Unit { get; init; }

    /// <summary>The known finding that was checked again.</summary>
    public required Guid? Finding { get; init; }

    public required string Rule { get; init; }

    public required string Title { get; init; }

    /// <summary>As the agent that made the statement judged it.</summary>
    public required Severity Severity { get; init; }

    public required string RootCause { get; init; }

    public required string Trigger { get; init; }

    public required string Impact { get; init; }

    /// <summary>Why it has this status: the reasoning of the check, or what was wrong with the statement.</summary>
    public required string? Reason { get; init; }

    /// <summary>What would settle the question.</summary>
    public required IReadOnlyList<string> Missing { get; init; }

    public required IReadOnlyList<EvidenceAnchor> Places { get; init; }

    /// <summary>Hash of the file with the code the check has looked at. Null: it was not checked.</summary>
    public string? Artifact { get; init; }

    public static RunStatementView From(Candidate row)
    {
        var details = JsonSerializer.Deserialize<Agents.CandidateDetails>(row.Details, AuditMeshJson.Options)!;
        return new RunStatementView
        {
            Id = row.Id,
            Status = row.Status,
            Unit = row.UnitKey,
            Finding = row.FindingId,
            Rule = row.Rule,
            Title = details.Statement.Title,
            Severity = details.Statement.Severity,
            RootCause = details.Statement.RootCause,
            Trigger = details.Statement.Trigger,
            Impact = details.Statement.Impact,
            Reason = row.Reason,
            Missing = row.Verification is { } check ? JsonSerializer.Deserialize<Agents.VerificationDetails>(check, AuditMeshJson.Options)!.Missing : [],
            Places = details.Anchors,
            Artifact = row.Artifact,
        };
    }
}

public sealed record FindingEventView(long Version, DateTimeOffset At, string Actor, FindingStatus Status, string? Reason, Guid? RunId, DateTimeOffset? ExpiresAt, Resolution? Resolution = null, DecisionKind? Decision = null);

/// <param name="Finding">The current state.</param>
/// <param name="Statement">What the last confirmation said.</param>
/// <param name="History">Every change of the state, the oldest first.</param>
/// <param name="LastCheck">How the last check of this finding ended, when it did not confirm it. An undecided one changes nothing, but the reader has to know.</param>
/// <param name="ConfirmedBy">The audit that confirmed it last, at <c>lastVerifiedAt</c>.</param>
public sealed record FindingDetails(FindingView Finding, StatementView Statement, IReadOnlyList<FindingEventView> History, LastCheckView? LastCheck = null, Guid? ConfirmedBy = null);

/// <param name="RunId">The audit.</param>
/// <param name="At">When it finished.</param>
/// <param name="Status">Inconclusive, refuted or gone.</param>
/// <param name="Reason">What the check said.</param>
/// <param name="Missing">What would settle the question.</param>
public sealed record LastCheckView(Guid RunId, DateTimeOffset At, CandidateStatus Status, string? Reason, IReadOnlyList<string> Missing)
{
    public static LastCheckView? From((Candidate Check, DateTimeOffset At)? last) => last is not { Check.Status: not CandidateStatus.Confirmed } found ? null
        : new LastCheckView(found.Check.RunId, found.At, found.Check.Status, found.Check.Reason, RunStatementView.From(found.Check).Missing);
}

public sealed record LinkView
{
    public required RepositoryId? Consumer { get; init; }

    public required RepositoryId? Provider { get; init; }

    public required ContractType Type { get; init; }

    public required string Contract { get; init; }

    public required EdgeOrigin Origin { get; init; }

    public required EdgeStrength Strength { get; init; }

    public required VersionState Version { get; init; }

    public required string? ConsumerVersion { get; init; }

    public required string? ProviderVersion { get; init; }

    public required CommitSha? ConsumerCommit { get; init; }

    public required CommitSha? ProviderCommit { get; init; }

    public required IReadOnlyList<GraphPlace> ConsumerPlaces { get; init; }

    public required IReadOnlyList<GraphPlace> ProviderPlaces { get; init; }

    public required string? Note { get; init; }

    /// <summary>What the descriptions of the contract say about the change.</summary>
    public required Compatibility Compatibility { get; init; }

    public required IReadOnlyList<ContractComparison> Comparisons { get; init; }

    public static LinkView From(GraphEdge row) => new()
    {
        Consumer = row.Consumer,
        Provider = row.Provider,
        Type = row.Type,
        Contract = row.Contract,
        Origin = row.Origin,
        Strength = row.Strength,
        Version = row.Version,
        ConsumerVersion = row.ConsumerVersion,
        ProviderVersion = row.ProviderVersion,
        ConsumerCommit = row.ConsumerCommit,
        ProviderCommit = row.ProviderCommit,
        ConsumerPlaces = row.ConsumerPlaces,
        ProviderPlaces = row.ProviderPlaces,
        Note = row.Note,
        Compatibility = row.Compatibility,
        Comparisons = row.Comparisons,
    };
}

public sealed record GraphView(IReadOnlyList<LinkView> Links, IReadOnlyList<IReadOnlyList<RepositoryId>> Cycles, IReadOnlyList<ImpactView> Impact);

/// <param name="Repository">A consumer, direct or indirect.</param>
/// <param name="Distance">Number of links to the asked repository.</param>
/// <param name="AfterUpgrade">Somebody on the way uses an older package, so the change arrives only after an upgrade.</param>
public sealed record ImpactView(RepositoryId Repository, int Distance, bool AfterUpgrade = false);

/// <param name="Id">Name in the settings.</param>
/// <param name="Enabled">The installation allows it.</param>
/// <param name="Available">It could be called now.</param>
/// <param name="Kind">What is behind it.</param>
/// <param name="Gaps">What it cannot do.</param>
/// <param name="Capabilities">Version and events of the program.</param>
/// <param name="Limits">Limits of the installation.</param>
/// <param name="Pause">Why nobody calls it.</param>
/// <param name="Today">Use since midnight UTC in all workspaces. Null for a caller who may not see the state of the system.</param>
public sealed record ProviderView(
    string Id, bool Enabled, bool Available, ProviderKind Kind, IReadOnlyList<ProviderGap> Gaps, AgentCapabilities? Capabilities, ProviderLimits Limits, ProviderPause? Pause, ProviderDay? Today = null);

/// <param name="Calls">Counted against the limit.</param>
/// <param name="CallsWithoutUsage">The provider reported no tokens for them. They may still have been paid for.</param>
/// <param name="ReportedTokens">Input and output. Null: no call has a report.</param>
/// <param name="CountedTokens">What the limit counts: the reports, and estimates for the rest.</param>
public sealed record ProviderDay(int Calls, int CallsWithoutUsage, long? ReportedTokens, long CountedTokens);

/// <param name="Reason">The failure that stopped the calls.</param>
/// <param name="RetryAt">When the next call may try. Null: after an operator resumed a run.</param>
public sealed record ProviderPause(AgentFailureKind Reason, DateTimeOffset? RetryAt);
