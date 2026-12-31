using Levante.AuditMesh.Application.Artifacts;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Findings;
using Microsoft.EntityFrameworkCore;

namespace Levante.AuditMesh.Persistence.Postgres;

internal sealed class PostgresArtifactStore(AuditMeshDbContext database) : IArtifactStore, IRetentionStore
{
    public Task AddAsync(EvidenceArtifact artifact, CancellationToken ct) => database.InTransactionAsync(
        async token =>
        {
            await database.LockAsync($"artifact/{artifact.Workspace}/{artifact.Sha256}", token);
            if (await FindAsync(artifact.Workspace, artifact.Sha256, token) is not { } known)
            {
                database.Add(artifact);
            }
            else if (known.ExpiresAt < artifact.ExpiresAt || known.RemovedAt is not null)
            {
                database.Update(known with { ExpiresAt = artifact.ExpiresAt, RemovedAt = null });
            }

            await database.SaveAsync(token);
            return true;
        },
        ct);

    public Task<EvidenceArtifact?> FindAsync(WorkspaceId workspace, string sha256, CancellationToken ct) =>
        database.Artifacts.FirstOrDefaultAsync(row => row.Workspace == workspace && row.Sha256 == sha256, ct);

    public async Task<IReadOnlyList<(WorkspaceId Workspace, string Sha256)>> ListExpiredAsync(DateTimeOffset before, int limit, CancellationToken ct) =>
        [.. (await Expired(before).OrderBy(static row => row.ExpiresAt).Take(limit).Select(static row => new { row.Workspace, row.Sha256 }).ToListAsync(ct))
            .Select(static item => (item.Workspace, item.Sha256))];

    public Task<bool> RemoveAsync(WorkspaceId workspace, string sha256, DateTimeOffset now, Func<EvidenceArtifact, bool> remove, CancellationToken ct) => database.InTransactionAsync(
        async token =>
        {
            await database.LockAsync($"artifact/{workspace}/{sha256}", token);
            if (await Expired(now).FirstOrDefaultAsync(row => row.Workspace == workspace && row.Sha256 == sha256, token) is not { } artifact || !remove(artifact))
            {
                return false;
            }

            database.Update(artifact with { RemovedAt = now });
            await database.SaveAsync(token);
            return true;
        },
        ct);

    /// <summary>
    /// A finding needs the evidence of its last occurrence while it can still ask for a decision: also an accepted or hidden one comes back
    /// when the decision ends.
    /// </summary>
    private IQueryable<EvidenceArtifact> Expired(DateTimeOffset before) => database.Artifacts.FromSql(
        $"""
        SELECT a.* FROM auditmesh.artifacts a
        WHERE a.expires_at < {before} AND a.removed_at IS NULL AND NOT EXISTS (
            SELECT 1 FROM auditmesh.findings f
            CROSS JOIN LATERAL (
                SELECT o.details ->> 'artifact' AS sha256 FROM auditmesh.finding_occurrences o JOIN auditmesh.runs r ON r.id = o.run_id
                WHERE o.finding_id = f.id ORDER BY r.created_at DESC LIMIT 1) last
            WHERE f.workspace = a.workspace AND f.status NOT IN ('Resolved', 'FalsePositive') AND last.sha256 = a.sha256)
        """);
}
