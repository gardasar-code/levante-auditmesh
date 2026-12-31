using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Access;

namespace Levante.AuditMesh.Application.Access;

/// <summary>
/// Who calls and what they may see (ADR-008). Every use case requires it, so an adapter cannot forget the check. An object
/// outside the scope looks like a missing one; only an action on a visible object is reported as forbidden.
/// </summary>
public sealed record AccessContext
{
    public required string Actor { get; init; }

    public required Role Role { get; init; }

    public required IReadOnlyList<WorkspaceGrant> Grants { get; init; }

    public required AccessChannel Channel { get; init; }

    /// <summary>Names of the commands this caller was given one by one. Null: the role alone decides.</summary>
    public IReadOnlySet<string>? AllowedCommands { get; init; }

    /// <summary>Names of the commands a person has to approve one by one (ADR-028).</summary>
    public IReadOnlySet<string>? ApprovedCommands { get; init; }

    public bool NeedsApproval(string command) => ApprovedCommands?.Contains(command) ?? false;

    public bool MayRun(string command) => AllowedCommands?.Contains(command) ?? true;

    public bool CanSee(WorkspaceId workspace) =>
        Role.Allows(AccessRight.Read) && Grants.Any(grant => grant.Workspace == workspace);

    public bool CanSee(WorkspaceId workspace, RepositoryId repository) =>
        Role.Allows(AccessRight.Read) && Grants.Any(grant => grant.Workspace == workspace && grant.Covers(repository));

    /// <returns>Null when the caller sees the whole workspace.</returns>
    public IReadOnlySet<RepositoryId>? VisibleRepositories(WorkspaceId workspace)
    {
        var grants = Grants.Where(grant => grant.Workspace == workspace).ToList();
        return CanSee(workspace) && grants.Exists(static grant => grant.Repositories is null)
            ? null
            : grants.Where(_ => CanSee(workspace)).SelectMany(static grant => grant.Repositories ?? new HashSet<RepositoryId>()).ToHashSet();
    }

    /// <summary>Checks an action on a workspace and on every repository it touches.</summary>
    public void Demand(AccessRight right, WorkspaceId workspace, params IEnumerable<RepositoryId> repositories)
    {
        if (!CanSee(workspace) || !repositories.All(repository => CanSee(workspace, repository)))
        {
            throw new ObjectNotFoundException();
        }

        if (!Role.Allows(right))
        {
            throw new AccessForbiddenException(right);
        }
    }

    /// <summary>
    /// Checks something that belongs to the installation and not to one workspace, for example a provider. There is one role for each
    /// caller, so the administrator of any workspace is meant.
    /// </summary>
    public void DemandInstallation(AccessRight right)
    {
        if (!Role.Allows(right))
        {
            throw new AccessForbiddenException(right);
        }
    }

    /// <summary>
    /// Checks an action on the workspace as a whole. A caller limited to some repositories must not change what concerns the
    /// others.
    /// </summary>
    public void DemandWholeWorkspace(AccessRight right, WorkspaceId workspace)
    {
        Demand(right, workspace);
        if (!Grants.Any(grant => grant.Workspace == workspace && grant.Repositories is null))
        {
            throw new AccessForbiddenException(right);
        }
    }
}
