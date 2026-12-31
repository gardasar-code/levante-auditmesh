using Levante.AuditMesh.Application.Semantics;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Runs;
using Microsoft.EntityFrameworkCore;

namespace Levante.AuditMesh.Persistence.Postgres;

internal sealed class PostgresCodeFactsStore(AuditMeshDbContext database) : ICodeFactsStore
{
    public Task<string?> FindAsync(WorkspaceId workspace, RepositoryId repository, string inputHash, CancellationToken ct) =>
        database.CodeFacts.Where(row => row.Workspace == workspace && row.Repository == repository && row.InputHash == inputHash)
            .OrderByDescending(static row => row.RunId).Select(static row => row.Sha256).FirstOrDefaultAsync(ct);

    public Task AddAsync(IReadOnlyList<CodeFactsReference> references, CancellationToken ct)
    {
        database.AddRange(references);
        return database.SaveAsync(ct);
    }

    public async Task<IReadOnlyList<CodeFactsReference>> ListAsync(Guid runId, CancellationToken ct) =>
        await database.CodeFacts.Where(row => row.RunId == runId)
            .OrderBy(static row => row.Repository).ThenBy(static row => row.Language).ThenBy(static row => row.Module).ToListAsync(ct);
}
