using Levante.AuditMesh.Application.Access;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Access;

namespace Levante.AuditMesh.Host.Access;

/// <summary>What the API tells a caller about themselves.</summary>
internal sealed record Caller
{
    public required string Name { get; init; }

    public required Role Role { get; init; }

    public required IReadOnlyList<WorkspaceId> Workspaces { get; init; }

    public static Caller From(AccessContext access) => new()
    {
        Name = access.Actor,
        Role = access.Role,
        Workspaces = [.. access.Grants.Select(static grant => grant.Workspace)],
    };
}
