using System.Text.Json;
using Levante.AuditMesh.Application.Agents;
using Levante.AuditMesh.Application.Planning;
using Levante.AuditMesh.Application.Runs;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Findings;
using Levante.AuditMesh.Domain.Runs;

namespace Levante.AuditMesh.Application.Findings;

/// <summary>
/// Turns checked candidates into findings. The rule for closing: silence is not evidence. A finding is resolved only when the current source
/// was looked at for exactly this defect and contradicts it, or when the code is gone and everything around it was checked.
/// </summary>
public sealed class ReconcileHandler(ICandidateStore candidates, IPlanStore plans, IFindingStore findings, TimeProvider time) : IStageHandler
{
    public const string Actor = "auditmesh";

    public RunStage Stage => RunStage.Reconcile;

    public Task<TaskOutcome> ExecuteAsync(ClaimedTask task, CancellationToken ct) =>
        Task.FromResult<TaskOutcome>(new TaskOutcome.Completed(Commit: token => task.Run.Proposal is null ? ReconcileAsync(task.Run, token) : CloseAsync(task.Run, token)));

    /// <summary>A proposed change is not the state of the branch. Its results go into the report only (ADR-030).</summary>
    private async Task CloseAsync(AuditRun run, CancellationToken ct)
    {
        await FinishUnitsAsync(run, ct);
        foreach (var candidate in (await candidates.ListAsync(run.Id, ct)).Where(static item => item.Status == CandidateStatus.Pending))
        {
            await candidates.UpdateAsync(Unanswered(candidate), ct);
        }
    }

    private static Candidate Unanswered(Candidate candidate) => candidate with { Status = CandidateStatus.Inconclusive, Reason = "The check did not finish." };

    private async Task ReconcileAsync(AuditRun run, CancellationToken ct)
    {
        await findings.LockAsync(run.Workspace, ct);
        await ReopenExpiredAsync(run, ct);
        var units = await FinishUnitsAsync(run, ct);
        HashSet<Guid> confirmed = [];
        List<Candidate> rechecks = [];
        foreach (var candidate in await candidates.ListAsync(run.Id, ct))
        {
            if (candidate.Status == CandidateStatus.Pending)
            {
                await candidates.UpdateAsync(Unanswered(candidate), ct);
            }
            else if (candidate.Status == CandidateStatus.Confirmed)
            {
                confirmed.Add(await ConfirmAsync(run, candidate, confirmed, ct));
            }
            else if (candidate.FindingId is not null)
            {
                rechecks.Add(candidate);
            }
        }

        foreach (var recheck in rechecks.Where(item => !confirmed.Contains(item.FindingId!.Value)))
        {
            await TryResolveAsync(run, recheck, units, ct);
        }
    }

    private async Task<Guid> ConfirmAsync(AuditRun run, Candidate candidate, HashSet<Guid> confirmed, CancellationToken ct)
    {
        var details = JsonSerializer.Deserialize<CandidateDetails>(candidate.Details, AuditMeshJson.Options)!;
        var verification = JsonSerializer.Deserialize<VerificationDetails>(candidate.Verification!, AuditMeshJson.Options)!;
        var now = time.GetUtcNow();
        var fingerprint = FindingIdentity.Fingerprint(run.Workspace, candidate.Rule, details.Anchors);
        var finding = candidate.FindingId is { } known
            ? await findings.FindAsync(run.Workspace, known, ct)
            : await findings.FindByFingerprintAsync(run.Workspace, fingerprint, ct) ?? await FindRenamedAsync(run, candidate.Rule, details.Anchors, ct);
        if (finding is null)
        {
            finding = new Finding
            {
                Id = Guid.CreateVersion7(now),
                Workspace = run.Workspace,
                Fingerprint = fingerprint,
                Repositories = [.. details.Anchors.Select(static item => item.Repository).Distinct().OrderBy(static id => id.Value, StringComparer.Ordinal)],
                Rule = candidate.Rule,
                Title = details.Statement.Title,
                Severity = verification.Severity,
                Confidence = verification.Confidence,
                FirstObservedAt = now,
                LastObservedAt = now,
                LastVerifiedAt = now,
            };
            await findings.AddAsync(finding, Event(finding, run, "Confirmed for the first time."), ct);
        }
        else
        {
            if (finding.Fingerprint != fingerprint && await findings.FindByFingerprintAsync(run.Workspace, fingerprint, ct) is null)
            {
                await findings.AddAliasAsync(new FindingAlias { Workspace = run.Workspace, Fingerprint = fingerprint, FindingId = finding.Id }, ct);
            }

            finding = finding with { LastObservedAt = now, LastVerifiedAt = now, Severity = verification.Severity, Confidence = verification.Confidence };
            await findings.ObserveAsync(finding, ct);
            if (finding.Status == FindingStatus.Resolved)
            {
                await ChangeAsync(finding, FindingStatus.Regressed, "The defect was confirmed again.", run, ct);
            }
        }

        if (!confirmed.Contains(finding.Id))
        {
            await findings.AddOccurrenceAsync(
                new FindingOccurrence
                {
                    FindingId = finding.Id,
                    RunId = run.Id,
                    Details = JsonSerializer.Serialize(new OccurrenceDetails(details.Statement, details.Anchors, verification, candidate.Artifact!), AuditMeshJson.Options),
                },
                ct);
        }

        return finding.Id;
    }

    /// <summary>The same lines under another name: a type or a file was renamed or moved.</summary>
    private async Task<Finding?> FindRenamedAsync(AuditRun run, string rule, IReadOnlyList<EvidenceAnchor> anchors, CancellationToken ct)
    {
        var hashes = FindingIdentity.Main(anchors).Select(static item => (item.Repository, item.Sha256)).ToList();
        var gone = (await candidates.ListAsync(run.Id, ct)).Where(static item => item.Status == CandidateStatus.Gone).Select(static item => item.FindingId).ToHashSet();
        foreach (var finding in await findings.ListAsync(run.Workspace, [FindingStatus.Open, FindingStatus.Regressed], ct))
        {
            if (finding.Rule == rule && gone.Contains(finding.Id)
                && FindingIdentity.Main((await findings.GetLastDetailsAsync(finding.Id, ct)).Anchors).Select(static item => (item.Repository, item.Sha256)).SequenceEqual(hashes))
            {
                return finding;
            }
        }

        return null;
    }

    private async Task TryResolveAsync(AuditRun run, Candidate recheck, IReadOnlyList<AnalysisUnit> units, CancellationToken ct)
    {
        if (await findings.FindAsync(run.Workspace, recheck.FindingId!.Value, ct) is not { Status: FindingStatus.Open or FindingStatus.Regressed } finding)
        {
            return;
        }

        if (recheck.Status == CandidateStatus.Refuted)
        {
            var same = JsonSerializer.Deserialize<CandidateDetails>(recheck.Details, AuditMeshJson.Options)!.SameCode;
            await ObserveAndResolveAsync(
                same == true ? $"The code is the same as when it was confirmed, but this check contradicts it: {recheck.Reason}" : $"The current source contradicts it: {recheck.Reason}",
                same switch { true => Resolution.SameCode, false => Resolution.CodeChanged, null => null });
        }
        else if (recheck.Status == CandidateStatus.Gone && finding.Repositories.All(IsCovered))
        {
            await ObserveAndResolveAsync("The code does not exist any more, and the rest of the repository was checked.", Resolution.CodeGone);
        }

        async Task ObserveAndResolveAsync(string reason, Resolution? resolution)
        {
            finding = finding with { LastVerifiedAt = time.GetUtcNow() };
            await findings.ObserveAsync(finding, ct);
            await ChangeAsync(finding, FindingStatus.Resolved, reason, run, ct, resolution);
        }

        bool IsCovered(RepositoryId repository)
        {
            var related = units.Where(unit => unit.Covers(repository) && unit.Profile == RuleCatalog.ProfileOf(finding.Rule)).ToList();
            return related.Count > 0 && related.All(static unit => unit.Status is UnitStatus.Checked or UnitStatus.Reused);
        }
    }

    private async Task ReopenExpiredAsync(AuditRun run, CancellationToken ct)
    {
        foreach (var finding in await findings.ListAsync(run.Workspace, [FindingStatus.AcceptedRisk, FindingStatus.Suppressed], ct))
        {
            if (finding.ExpiresAt <= time.GetUtcNow())
            {
                await ChangeAsync(finding with { ExpiresAt = null }, FindingStatus.Open, "The decision has expired.", run, ct);
            }
        }
    }

    /// <summary>A unit without an answer is a gap and not a result.</summary>
    private async Task<IReadOnlyList<AnalysisUnit>> FinishUnitsAsync(AuditRun run, CancellationToken ct)
    {
        foreach (var unit in (await plans.ListUnitsAsync(run.Id, ct)).Where(static unit => unit.Status == UnitStatus.Planned))
        {
            await plans.SetUnitStatusAsync(run.Id, unit.Key, UnitStatus.Failed, "The analysis gave no valid answer.", ct);
        }

        return await plans.ListUnitsAsync(run.Id, ct);
    }

    private Task ChangeAsync(Finding finding, FindingStatus status, string reason, AuditRun run, CancellationToken ct, Resolution? resolution = null)
    {
        var changed = finding with { Status = status, Resolution = resolution, Version = finding.Version + 1 };
        return findings.ChangeAsync(changed, Event(changed, run, reason), ct);
    }

    private FindingEvent Event(Finding finding, AuditRun run, string reason) => new()
    {
        FindingId = finding.Id,
        Version = finding.Version,
        At = time.GetUtcNow(),
        Actor = Actor,
        Status = finding.Status,
        Resolution = finding.Resolution,
        Reason = reason,
        RunId = run.Id,
    };
}
