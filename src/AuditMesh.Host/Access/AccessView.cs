using Levante.AuditMesh.Application.Access;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Access;
using Levante.AuditMesh.Host.Mcp;

namespace Levante.AuditMesh.Host.Access;

/// <summary>Who has access, without hashes of tokens and without subjects of the authorization server.</summary>
/// <param name="Principals">Only those with a grant for a workspace the caller has as a whole.</param>
/// <param name="Mcp">The own MCP server.</param>
internal sealed record AccessView(IReadOnlyList<PrincipalView> Principals, McpServerView Mcp)
{
    public static AccessView Create(AccessContext access, AccessOptions options, McpOptions mcp)
    {
        access.DemandInstallation(AccessRight.Administer);
        var known = access.Grants.Where(static grant => grant.Repositories is null).Select(static grant => grant.Workspace).ToHashSet();
        return new AccessView(
            [
                .. options.Tokens.Select(item => Describe(item, PrincipalKind.Token, known)).Concat((options.OAuth?.Principals ?? []).Select(item => Describe(item, PrincipalKind.OAuth, known)))
                    .Where(static item => item.Grants.Count > 0),
            ],
            new McpServerView(McpExtensions.Path, mcp.AllowWriteTools, mcp.RequestsPerMinute, mcp.MaxResultBytes, options.OAuth?.Authority));
    }

    private static PrincipalView Describe(AccessOptions.PrincipalOptions item, PrincipalKind kind, HashSet<WorkspaceId> known) => new(
        item.Name, kind, item.Role, item.ExpiresAt,
        [.. item.ToContext(AccessChannel.Rest, null).Grants.Where(grant => known.Contains(grant.Workspace)).Select(static grant => new GrantView(grant.Workspace, [.. grant.Repositories ?? new HashSet<RepositoryId>()]))],
        item.McpTools, item.ApprovalTools);
}

internal enum PrincipalKind
{
    Token,
    OAuth,
}

/// <param name="Name">As in the audit trail.</param>
/// <param name="Kind">How they sign in.</param>
/// <param name="Role">What they may do.</param>
/// <param name="ExpiresAt">Null: never.</param>
/// <param name="Grants">Where.</param>
/// <param name="McpTools">Tools that change something. They work only when the server allows them and the role is enough.</param>
/// <param name="ApprovalTools">Those of them that need a person for each call.</param>
internal sealed record PrincipalView(string Name, PrincipalKind Kind, Role Role, DateTimeOffset? ExpiresAt, IReadOnlyList<GrantView> Grants, IReadOnlyList<string> McpTools, IReadOnlyList<string> ApprovalTools);

/// <param name="Workspace">The workspace.</param>
/// <param name="Repositories">Empty: all.</param>
internal sealed record GrantView(WorkspaceId Workspace, IReadOnlyList<RepositoryId> Repositories);

internal sealed record McpServerView(string Path, bool AllowWriteTools, int RequestsPerMinute, int MaxResultBytes, string? Authority);
