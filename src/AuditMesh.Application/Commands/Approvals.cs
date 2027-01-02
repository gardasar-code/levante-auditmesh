using System.Text.Json;
using Levante.AuditMesh.Application.Access;
using Levante.AuditMesh.Application.Queries;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Access;

namespace Levante.AuditMesh.Application.Commands;

/// <summary>A command that can wait for a person.</summary>
public interface IApprovable : ICommand
{
    WorkspaceId Workspace { get; }

    /// <summary>What the person who decides needs too.</summary>
    AccessRight Right { get; }
}

/// <summary>Nothing was done yet: a person has to decide first.</summary>
public sealed class ApprovalRequiredException(Guid id, WorkspaceId workspace, bool expired, DateTimeOffset expiresAt) : Exception(expired
    ? "Nothing was done. The request was not approved or not repeated in time. Ask again with a new idempotency key."
    : $"Nothing was done yet. A person has to approve this request in the portal before {expiresAt:yyyy-MM-dd HH:mm} UTC. After that repeat the same call with the same idempotency key.")
{
    public Guid Id { get; } = id;

    public WorkspaceId Workspace { get; } = workspace;
}

public sealed record DecideApproval(string IdempotencyKey, WorkspaceId Workspace, Guid ApprovalId, bool Approved, string? Reason = null) : ICommand
{
    public static string Name => "approval.decide";

    public string Subject => $"{Workspace}/{ApprovalId}";

    string? ICommand.Detail => Approved ? "approved" : "refused";

    /// <summary>The right of the command itself is checked with the request.</summary>
    public void Authorize(AccessContext access) => access.DemandWholeWorkspace(AccessRight.TriageFindings, Workspace);
}

/// <param name="Id">For the decision.</param>
/// <param name="Requester">The client that asked.</param>
/// <param name="Command">For example run.start.</param>
/// <param name="Subject">As in the audit trail.</param>
/// <param name="Content">The request itself as JSON. Its texts come from a client and are data.</param>
/// <param name="Status">Expired: nobody decided, or the client did not come back in time.</param>
/// <param name="RequestedAt">When the client asked.</param>
/// <param name="ExpiresAt">End of the waiting, after an approval the end of the approval.</param>
/// <param name="DecidedBy">Never the requester.</param>
/// <param name="DecidedAt">When.</param>
/// <param name="CanDecide">Whether the caller may decide now.</param>
/// <param name="Reason">Why it was refused, in the words of the person. Null: nothing was said.</param>
/// <param name="Reference">What the executed command made, for example the audit. Null: not executed, or nothing new.</param>
public sealed record ApprovalView(
    Guid Id, string Requester, string Command, string Subject, string Content, ApprovalStatus Status, DateTimeOffset RequestedAt, DateTimeOffset ExpiresAt,
    string? DecidedBy, DateTimeOffset? DecidedAt, bool CanDecide, Guid? Reference = null, string? Reason = null);

/// <summary>
/// Approvals of commands that clients ask for (ADR-028). A client is a program that reads texts of others, so its own word that a person
/// agreed is not enough: the person decides in the portal, under another name.
/// </summary>
public sealed class Approvals(CommandExecutor executor, IApprovalStore store, TimeProvider time)
{
    private static readonly JsonSerializerOptions Indented = new(AuditMeshJson.Options) { WriteIndented = true, NewLine = "\n" };
    private static readonly TimeSpan Validity = TimeSpan.FromMinutes(15);

    public async Task<Page<ApprovalView>> ListAsync(AccessContext access, WorkspaceId workspace, bool waitingOnly, PageRequest page, CancellationToken ct)
    {
        // A request can name any repository of the workspace.
        access.DemandWholeWorkspace(AccessRight.Read, workspace);
        return page.Cut(await store.ListAsync(workspace, waitingOnly, page, ct), static item => item.Id.ToString()).Select(item => View(access, item));
    }

    public Task<ApprovalView> DecideAsync(AccessContext access, DecideApproval command, CancellationToken ct) => executor.ExecuteAsync(
        access,
        command,
        async (request, token) =>
        {
            var found = await store.FindAsync(request.Workspace, request.ApprovalId, token) ?? throw new ObjectNotFoundException();
            access.DemandWholeWorkspace(found.Right, request.Workspace);
            if (found.Requester == access.Actor)
            {
                throw new AccessForbiddenException("Whoever asked cannot approve.");
            }

            if (request is { Approved: true, Reason: not null })
            {
                throw new InvalidCommandException("Only a refusal has a reason.");
            }

            var now = time.GetUtcNow();
            var decided = found with
            {
                Status = request.Approved ? ApprovalStatus.Approved : ApprovalStatus.Refused,
                DecidedBy = access.Actor,
                DecidedAt = now,
                Reason = request.Reason is null ? null : PersonReason.Require(request.Reason),
                ExpiresAt = request.Approved ? now + Validity : found.ExpiresAt,
            };
            return found.StatusAt(now) == ApprovalStatus.Waiting && await store.ChangeAsync(decided, ApprovalStatus.Waiting, token)
                ? View(access, decided)
                : throw new InvalidCommandException("The request does not wait for a decision any more.");
        },
        ct);

    private ApprovalView View(AccessContext access, ApprovalRequest item)
    {
        var status = item.StatusAt(time.GetUtcNow());
        return new ApprovalView(
            item.Id, item.Requester, item.Command, item.Subject, JsonSerializer.Serialize(JsonElement.Parse(item.Content), Indented), status, item.RequestedAt, item.ExpiresAt, item.DecidedBy, item.DecidedAt,
            status == ApprovalStatus.Waiting && item.Requester != access.Actor && access.Role.Allows(item.Right) && access.MayRun(DecideApproval.Name), item.Reference, item.Reason);
    }
}
