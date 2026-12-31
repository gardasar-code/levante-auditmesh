namespace Levante.AuditMesh.Infrastructure.Integrations;

/// <summary>Section "Integrations": what the installation allows for webhooks and messages. By default nothing is allowed.</summary>
public sealed record IntegrationOptions
{
    /// <summary>Public receivers, with a port when it is not 443. Only https.</summary>
    public IReadOnlyList<string> AllowedHosts { get; init; } = [];

    /// <summary>Receivers inside the own network, with a port when it is not the usual one. They can have a private address and use http.</summary>
    public IReadOnlyList<string> PrivateHosts { get; init; } = [];

    /// <summary>One file per credential. The name of the file is the name of the credential.</summary>
    public string? SecretsDirectory { get; init; }
}
