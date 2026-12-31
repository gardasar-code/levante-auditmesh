namespace Levante.AuditMesh.Infrastructure.Context;

/// <summary>What the installation allows. The settings of a workspace cannot extend it. By default nothing is allowed.</summary>
public sealed record ContextOptions
{
    /// <summary>Public MCP servers, with a port when it is not 443. Only https.</summary>
    public IReadOnlyList<string> AllowedHosts { get; init; } = [];

    /// <summary>Servers inside the own network, with a port when it is not the usual one. They can have a private address and use http.</summary>
    public IReadOnlyList<string> PrivateHosts { get; init; } = [];

    /// <summary>One file with a token per credential. The name of the file is the name of the credential.</summary>
    public string? SecretsDirectory { get; init; }
}
