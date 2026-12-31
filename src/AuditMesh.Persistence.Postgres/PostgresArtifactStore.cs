using Levante.AuditMesh.Application.Artifacts;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Findings;
using Microsoft.EntityFrameworkCore;

namespace Levante.AuditMesh.Persistence.Postgres;

internal sealed class PostgresArtifactStore(AuditMeshDbContext database) : IArtifactStore
{
    public Task AddAsync(EvidenceArtifact artifact, CancellationToken ct) => database.InTransactionAsync(
        async token =>
        {
            await database.LockAsync($"artifact/{artifact.Workspace}/{artifact.Sha256}", token);
            if (await FindAsync(artifact.Workspace, artifact.Sha256, token) is not { } known)
            {
                database.Add(artifact);
            }
            else if (known.ExpiresAt < artifact.ExpiresAt)
            {
                database.Update(known with { ExpiresAt = artifact.ExpiresAt });
            }

            await database.SaveAsync(token);
            return true;
        },
        ct);

    public Task<EvidenceArtifact?> FindAsync(WorkspaceId workspace, string sha256, CancellationToken ct) =>
        database.Artifacts.FirstOrDefaultAsync(row => row.Workspace == workspace && row.Sha256 == sha256, ct);
}
