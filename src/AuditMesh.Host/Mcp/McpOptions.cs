namespace Levante.AuditMesh.Host.Mcp;

/// <summary>Section "Mcp".</summary>
internal sealed class McpOptions
{
    public const string Section = "Mcp";

    /// <summary>A larger answer is replaced by an error that says how to ask for less. It would only fill the context of the client.</summary>
    public int MaxResultBytes { get; init; } = 256 * 1024;

    /// <summary>Without it the tools that change something do not exist.</summary>
    public bool AllowWriteTools { get; init; }

    /// <summary>Address of the portal, for example https://audit.example.com. A client that can open addresses for its user is sent there for an approval.</summary>
    public string? PortalUrl { get; init; }

    /// <summary>For each caller. A client in a loop must not take the server from the others.</summary>
    public int RequestsPerMinute { get; init; } = 300;
}
