namespace Levante.AuditMesh.Host.Background;

/// <summary>What this process does besides taking work.</summary>
/// <param name="IsWorker">
/// A further process of the same installation: no API, no MCP, no settings of its own. It only takes work, and it is not ready while it may not.
/// </param>
internal sealed record HostRole(bool IsWorker)
{
    public const string WorkerCommand = "worker";

    public static HostRole Read(string[] arguments) => new(arguments is [WorkerCommand]);
}
