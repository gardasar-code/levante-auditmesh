using Levante.AuditMesh.Application.Access;
using Levante.AuditMesh.Application.Commands;
using Levante.AuditMesh.Application.Security;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Access;
using Levante.AuditMesh.Domain.Findings;

namespace Levante.AuditMesh.Application.Findings;

/// <summary>
/// A decision of a person. "Resolved" is not among them: whether a defect is fixed is decided by a check of the source.
/// </summary>
/// <param name="IdempotencyKey">Chosen by the caller.</param>
/// <param name="Workspace">Workspace of the finding.</param>
/// <param name="FindingId">The finding.</param>
/// <param name="Status">Accepted risk, false positive, suppressed, or open again.</param>
/// <param name="Reason">Required: somebody will read it later.</param>
/// <param name="ExpectedVersion">Version the person saw.</param>
/// <param name="ExpiresAt">End of an accepted risk or of a suppression.</param>
public sealed record TriageFinding(
    string IdempotencyKey, WorkspaceId Workspace, Guid FindingId, FindingStatus Status, string Reason, long ExpectedVersion, DateTimeOffset? ExpiresAt = null) : IApprovable
{
    public static string Name => "finding.triage";

    AccessRight IApprovable.Right => AccessRight.TriageFindings;

    public string Subject => $"{Workspace}/{FindingId}";

    string? ICommand.Detail => Trail.Label(Status);

    public void Authorize(AccessContext access) => access.Demand(AccessRight.TriageFindings, Workspace);
}

public sealed record FindingState(Guid Id, FindingStatus Status, long Version);

public sealed class FindingCommands(CommandExecutor executor, IFindingStore findings, TimeProvider time)
{
    private const int MaxReason = 1000;

    public Task<FindingState> TriageAsync(AccessContext access, TriageFinding command, CancellationToken ct) => executor.ExecuteAsync(
        access,
        command,
        async (request, token) =>
        {
            var finding = await findings.FindAsync(request.Workspace, request.FindingId, token) ?? throw new ObjectNotFoundException();
            access.Demand(AccessRight.TriageFindings, request.Workspace, finding.Repositories);
            if (request.Status is not (FindingStatus.AcceptedRisk or FindingStatus.FalsePositive or FindingStatus.Suppressed or FindingStatus.Open))
            {
                throw new InvalidCommandException("A person can accept a risk, mark a false positive, suppress or reopen.");
            }

            if (string.IsNullOrWhiteSpace(request.Reason) || request.Reason.Length > MaxReason)
            {
                throw new InvalidCommandException($"A reason of 1 to {MaxReason} characters is required.");
            }

            if (request.ExpiresAt is { } end && (end <= time.GetUtcNow() || request.Status is not (FindingStatus.AcceptedRisk or FindingStatus.Suppressed)))
            {
                throw new InvalidCommandException("An end in the future is possible for an accepted risk and for a suppression.");
            }

            VersionConflictException.ThrowIfDifferent(request.ExpectedVersion, finding.Version);
            var changed = finding with { Status = request.Status, Resolution = null, ExpiresAt = request.ExpiresAt?.ToUniversalTime(), Version = finding.Version + 1 };
            await findings.ChangeAsync(
                changed,
                new FindingEvent
                {
                    FindingId = finding.Id,
                    Version = changed.Version,
                    At = time.GetUtcNow(),
                    Actor = access.Actor,
                    Status = changed.Status,
                    Reason = Redactor.Redact(request.Reason),
                    ExpiresAt = changed.ExpiresAt,
                },
                token);
            return new FindingState(changed.Id, changed.Status, changed.Version);
        },
        ct);
}
