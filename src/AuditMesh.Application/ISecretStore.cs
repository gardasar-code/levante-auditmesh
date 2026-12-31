using Levante.AuditMesh.Domain;

namespace Levante.AuditMesh.Application;

/// <summary>Credentials for other servers. A value is read at the moment of use and never stored.</summary>
public interface ISecretStore
{
    /// <returns>Null when there is no such credential on this server.</returns>
    Task<string?> FindAsync(SecretRef reference, CancellationToken ct);
}
