using System.Text;
using System.Text.Json;
using Levante.AuditMesh.Application.Agents;
using Levante.AuditMesh.Application.Alerts;
using Levante.AuditMesh.Application.Artifacts;
using Levante.AuditMesh.Application.Findings;
using Levante.AuditMesh.Application.Planning;
using Levante.AuditMesh.Application.Queries;
using Levante.AuditMesh.Application.Reports;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Alerts;
using Levante.AuditMesh.Domain.Findings;
using Levante.AuditMesh.Domain.Runs;

namespace Levante.AuditMesh.Application.Runs;

/// <summary>Ends a run: writes the report and says whether everything was looked at.</summary>
public sealed class ReportHandler(
    IRunStore runs, IPlanStore plans, IFindingStore findings, ICandidateStore candidates, IAuditReader reader, IAlertStore alertStore, AlertsView alertsView,
    IArtifactStore artifacts, ArtifactService storage, TimeProvider time) : IStageHandler
{
    public RunStage Stage => RunStage.Report;

    public async Task<TaskOutcome> ExecuteAsync(ClaimedTask task, CancellationToken ct)
    {
        var run = task.Run;
        var coverage = await AuditQueries.ReadCoverageAsync(reader, plans, run, ct);
        var gap = FindGap(coverage, await reader.ListTasksAsync(run.Id, AuditTaskStatus.Failed, PageRequest.Create(null, PageRequest.MaxLimit), ct));
        var edges = await plans.ListEdgesAsync(run.Id, ct);
        var statements = await candidates.ListAsync(run.Id, ct);
        var settings = WorkspaceSettings.FromJson(run.Configuration);
        var report = new RunReport
        {
            SchemaVersion = RunReport.CurrentVersion,
            ProductVersion = ProductInfo.Current.Version,
            RunId = run.Id,
            Workspace = run.Workspace,
            Mode = run.Mode,
            Trigger = run.Trigger,
            RequestedBy = run.RequestedBy,
            Proposal = run.Proposal,
            ConfigurationHash = run.ConfigurationHash,
            CreatedAt = run.CreatedAt,
            GeneratedAt = time.GetUtcNow(),
            Incomplete = gap,
            Snapshots = [.. (await runs.ListSnapshotsAsync(run.Id, ct)).Select(SnapshotView.From)],
            Findings = run.Proposal is null
                ? await ReadFindingsAsync(run.Id, ct)
                : await ProposalFindings.ReadAsync(run, statements, findings, time.GetUtcNow(), ct),
            Undecided = [.. statements.Where(static item => item.Status == CandidateStatus.Inconclusive).Select(RunStatementView.From)
                .OrderByDescending(static item => item.Severity).ThenBy(static item => item.Id).Take(RunReport.MaxUndecided)],
            Coverage = coverage,
            Links = LinkCounts.From(edges),
            Agents = settings.Agents.Used(new AgentChoice { Provider = settings.Provider, Model = settings.Model }),
            Context = [.. (await plans.ListContextAsync(run.Id, ct)).Select(ContextView.From)],
            Usage = AuditQueries.Summarize(await reader.ListExecutionsAsync(run.Id, ct)),
            Artifacts = [],
        };
        var (matched, uses) = await MatchAsync(run, report, ct);
        report = report with { Contracts = ReportContract.From(edges), Artifacts = await ReadManifestAsync(run.Workspace, report.Findings, ct), Findings = matched, Alerts = [.. uses.Select(AlertUseView.From)] };
        EvidenceArtifact[] files =
        [
            await SaveAsync(RunReport.JsonMediaType, JsonSerializer.SerializeToUtf8Bytes(report, AuditMeshJson.Options)),
            await SaveAsync(RunReport.MarkdownMediaType, Encoding.UTF8.GetBytes(MarkdownReport.Write(report))),
            await SaveAsync(SarifReport.MediaType, SarifReport.Write(report)),
        ];
        return new TaskOutcome.Completed(
            Gap: gap,
            Commit: async token =>
            {
                foreach (var file in files)
                {
                    await artifacts.AddAsync(file, token);
                }

                await alertStore.UpdateUsesAsync(uses, token);
                await reader.AddReportsAsync(
                    [
                        new RunReportFile { RunId = run.Id, Format = ReportFormat.Json, Sha256 = files[0].Sha256 },
                        new RunReportFile { RunId = run.Id, Format = ReportFormat.Markdown, Sha256 = files[1].Sha256 },
                        new RunReportFile { RunId = run.Id, Format = ReportFormat.Sarif, Sha256 = files[2].Sha256 },
                    ],
                    token);
            });

        // The texts retell the source, so a report is protected like it.
        Task<EvidenceArtifact> SaveAsync(string mediaType, byte[] content) =>
            storage.SaveAsync(run.Workspace, run.Repositories, mediaType, Sensitivity.Source, content, ct);
    }

    /// <summary>Only the same lines count. A tool and an agent can mean different things there, so this is for the reader and decides nothing.</summary>
    private async Task<(IReadOnlyList<ReportFinding> Findings, IReadOnlyList<AlertUse> Uses)> MatchAsync(AuditRun run, RunReport report, CancellationToken ct)
    {
        var uses = await alertStore.ListUsesAsync(run.Id, ct);
        List<(RepositoryId Repository, CommitSha Commit, Alert Alert)> alerts = [];
        foreach (var repository in uses.Select(static use => use.Repository).Distinct())
        {
            var commit = report.Snapshots.First(item => item.Repository == repository).Commit;
            alerts.AddRange((await alertsView.ReadAsync(run, repository, uses, ct)).Select(alert => (repository, commit, alert)));
        }

        HashSet<(RepositoryId, CommitSha, Alert)> found = [];
        List<ReportFinding> findings = [];
        foreach (var finding in report.Findings)
        {
            var same = finding.Change == FindingChange.Resolved ? [] : alerts.Where(item => finding.Statement.Places.Any(place =>
                place.Repository == item.Repository && place.Commit == item.Commit && place.Path == item.Alert.Path
                && place.StartLine <= item.Alert.EndLine && item.Alert.StartLine <= place.EndLine)).ToList();
            found.UnionWith(same);
            findings.Add(finding with { Alerts = [.. same.Select(static item => $"{item.Alert.Tool}: {item.Alert.Rule}").Distinct()] });
        }

        return (findings, [.. uses.Select(use => use with { Matched = found.Count(item => item.Item1 == use.Repository && item.Item3.Source == use.Source && item.Item3.Tool == use.Tool) })]);
    }

    private static string? FindGap(CoverageView coverage, IReadOnlyList<AuditTask> failed)
    {
        var units = coverage.Units.Deferred + coverage.Units.Failed + coverage.Units.Planned;
        var files = coverage.Gaps.Where(static gap => gap.Kind == GapKind.Deferred).Sum(static gap => gap.Files);
        List<string> parts = [];
        if (units + files > 0)
        {
            parts.Add($"Not checked: {units} unit(s) and {files} more file(s).");
        }

        // A failed analysis is already a failed unit. An honest "undecided" is an answer and not a gap.
        if (failed.Count(static task => task.Stage == RunStage.Verify) is var checks and > 0)
        {
            parts.Add($"Checks without an answer: {checks}{(failed.Count > PageRequest.MaxLimit ? " or more" : string.Empty)}.");
        }

        if (coverage.Gaps.Where(static gap => gap.Kind == GapKind.NotRechecked).Sum(static gap => gap.Files) is var known and > 0)
        {
            parts.Add($"Known findings not checked again: they are in {known} file(s).");
        }

        if (coverage.Context.Missing > 0)
        {
            parts.Add($"Questions to external sources without an answer: {coverage.Context.Missing}.");
        }

        return parts.Count == 0 ? null : string.Join(' ', parts);
    }

    private async Task<IReadOnlyList<ReportFinding>> ReadFindingsAsync(Guid runId, CancellationToken ct)
    {
        List<ReportFinding> found = [];
        var seen = await reader.ListRunFindingsAsync(runId, ct);
        var details = await findings.ListLastDetailsAsync([.. seen.Select(static item => item.Finding.Id)], ct);
        foreach (var (finding, change) in seen)
        {
            found.Add(new ReportFinding(
                change switch
                {
                    null => FindingChange.Known,
                    { Version: 1 } => FindingChange.New,
                    { Status: FindingStatus.Resolved } => FindingChange.Resolved,
                    { Status: FindingStatus.Regressed } => FindingChange.Regressed,
                    _ => FindingChange.Reopened,
                },
                FindingView.From(finding),
                StatementView.From(details[finding.Id])));
        }

        return [.. found.OrderByDescending(static item => item.Finding.Severity).ThenBy(static item => item.Finding.Id)];
    }

    private async Task<IReadOnlyList<ReportArtifact>> ReadManifestAsync(WorkspaceId workspace, IReadOnlyList<ReportFinding> found, CancellationToken ct)
    {
        List<ReportArtifact> manifest = [];
        foreach (var sha256 in found.SelectMany(static item => (string?[])[item.Statement.Artifact, item.Statement.Test?.Artifact]).OfType<string>().Distinct().Order(StringComparer.Ordinal))
        {
            // Evidence of a finding that was only resolved now can be older than its retention.
            if (await artifacts.FindAsync(workspace, sha256, ct) is { } file)
            {
                manifest.Add(new ReportArtifact(file.Sha256, file.MediaType, file.Size, file.ExpiresAt));
            }
        }

        return manifest;
    }
}
