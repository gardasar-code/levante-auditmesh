using System.Text.Json;
using Levante.AuditMesh.Application.Agents;
using Levante.AuditMesh.Application.Findings;
using Levante.AuditMesh.Application.Queries;
using Levante.AuditMesh.Domain.Findings;
using Levante.AuditMesh.Domain.Runs;

namespace Levante.AuditMesh.Application.Reports;

/// <summary>
/// What the audit of a proposed change has to say (ADR-030). Nothing of it is stored as a finding: the change can be corrected, rejected
/// or never merged, and the findings describe the branch.
/// </summary>
internal static class ProposalFindings
{
    public static async Task<IReadOnlyList<ReportFinding>> ReadAsync(AuditRun run, IReadOnlyList<Candidate> candidates, IFindingStore findings, DateTimeOffset now, CancellationToken ct)
    {
        Dictionary<Guid, ReportFinding> found = [];
        foreach (var candidate in candidates.Where(static item => item.Status == CandidateStatus.Confirmed || (item.Status == CandidateStatus.Refuted && item.FindingId is not null)))
        {
            var details = JsonSerializer.Deserialize<CandidateDetails>(candidate.Details, AuditMeshJson.Options)!;
            var verification = JsonSerializer.Deserialize<VerificationDetails>(candidate.Verification!, AuditMeshJson.Options)!;
            var fingerprint = FindingIdentity.Fingerprint(run.Workspace, candidate.Rule, details.Anchors);
            var known = candidate.FindingId is { } id
                ? await findings.FindAsync(run.Workspace, id, ct)
                : await findings.FindByFingerprintAsync(run.Workspace, fingerprint, ct);
            var change = candidate.Status == CandidateStatus.Refuted ? FindingChange.Resolved
                : known is null ? FindingChange.New
                : known.Status == FindingStatus.Resolved ? FindingChange.Regressed
                : FindingChange.Known;
            if (change == FindingChange.Resolved && known?.Status is not (FindingStatus.Open or FindingStatus.Regressed))
            {
                continue;
            }

            var finding = known ?? new Finding
            {
                // The same defect has the same id after the next commit of the change.
                Id = new Guid(Convert.FromHexString(fingerprint).AsSpan(0, 16)),
                Workspace = run.Workspace,
                Fingerprint = fingerprint,
                Repositories = run.Repositories,
                Rule = candidate.Rule,
                Title = details.Statement.Title,
                Severity = verification.Severity,
                Confidence = verification.Confidence,
                FirstObservedAt = now,
                LastObservedAt = now,
                LastVerifiedAt = now,
            };

            // A confirmation counts more than a refutation of the same finding, as in the audits of the branch.
            var item = new ReportFinding(change, FindingView.From(finding), StatementView.From(new OccurrenceDetails(details.Statement, details.Anchors, verification, candidate.Artifact!)));
            if (!found.TryGetValue(finding.Id, out var other) || other.Change == FindingChange.Resolved)
            {
                found[finding.Id] = item;
            }
        }

        return [.. found.Values.OrderByDescending(static item => item.Finding.Severity).ThenBy(static item => item.Finding.Id)];
    }
}
