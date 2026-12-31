namespace Levante.AuditMesh.Application;

/// <summary>
/// Versions of the contracts (ADR-003). They change independently of the product version, and only for a breaking change. A reader
/// refuses a version it does not know.
/// </summary>
public sealed record ContractVersions
{
    public int Rest { get; init; } = 1;

    public int McpTools { get; init; } = 1;

    public int McpPrompts { get; init; } = 1;

    public int AccessConfiguration { get; init; } = 1;
}
