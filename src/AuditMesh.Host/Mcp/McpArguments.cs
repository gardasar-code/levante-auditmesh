using Levante.AuditMesh.Application.Commands;
using Levante.AuditMesh.Domain;

namespace Levante.AuditMesh.Host.Mcp;

/// <summary>Ids arrive as text from a model or a URI.</summary>
internal static class McpArguments
{
    public static WorkspaceId Workspace(string text) => WorkspaceId.TryParse(text, out var id) ? id : throw Invalid("workspace");

    public static RepositoryId? Repository(string? text) => text is null ? null : RepositoryId.TryParse(text, out var id) ? id : throw Invalid("repository");

    public static Guid Id(string text, string name) => Guid.TryParseExact(text, "D", out var id) ? id : throw Invalid(name);

    /// <summary>The value itself is not repeated.</summary>
    private static InvalidCommandException Invalid(string name) => new($"The id of the {name} is not valid.");
}
