namespace Levante.AuditMesh.Host.Mcp;

/// <summary>Section "Mcp".</summary>
internal sealed class McpOptions
{
    public const string Section = "Mcp";

    /// <summary>A larger answer is replaced by an error that says how to ask for less. It would only fill the context of the client.</summary>
    public int MaxResultBytes { get; init; } = 256 * 1024;
}
