using Levante.AuditMesh.Application;
using Levante.AuditMesh.Domain;

namespace Levante.AuditMesh.Infrastructure.Integrations;

internal sealed class FileSecrets(IntegrationOptions options) : ISecretStore
{
    public async Task<string?> FindAsync(SecretRef reference, CancellationToken ct)
    {
        // The name is a slug, it cannot contain a path.
        var file = options.SecretsDirectory is { } directory ? Path.Combine(directory, reference.Name) : null;
        return File.Exists(file) ? (await File.ReadAllTextAsync(file, ct)).Trim() : null;
    }
}
