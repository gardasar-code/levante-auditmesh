using Levante.AuditMesh.Application.Alerts;
using Levante.AuditMesh.Application.Queries;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Alerts;
using Microsoft.EntityFrameworkCore;

namespace Levante.AuditMesh.Persistence.Postgres;

internal sealed class PostgresAlertStore(AuditMeshDbContext database) : IAlertStore
{
    public Task AddAsync(IReadOnlyList<AlertImport> results, CancellationToken ct)
    {
        database.AddRange(results);
        return database.SaveAsync(ct);
    }

    public async Task<IReadOnlyList<AlertImport>> ListAsync(WorkspaceId workspace, IReadOnlySet<RepositoryId>? visible, PageRequest page, CancellationToken ct)
    {
        var after = page.AfterId;
        return await database.AlertImports.Where(row => row.Workspace == workspace)
            .If(visible is not null, row => visible!.Contains(row.Repository))
            .If(after is not null, row => row.Id < after)
            .OrderByDescending(static row => row.Id).Take(page.Limit + 1).ToListAsync(ct);
    }

    public async Task<IReadOnlyList<AlertImport>> ListForAsync(
        WorkspaceId workspace, RepositoryId repository, string source, string tool, CommitSha commit, int limit, CancellationToken ct) =>
        await database.AlertImports
            .Where(row => row.Workspace == workspace && row.Repository == repository && row.Source == source && row.Tool == tool && row.Status == AlertImportStatus.Accepted)
            .OrderByDescending(row => row.Commit == commit).ThenByDescending(static row => row.Id).Take(limit).ToListAsync(ct);

    public Task AddUsesAsync(IReadOnlyList<AlertUse> uses, CancellationToken ct)
    {
        database.AddRange(uses);
        return database.SaveAsync(ct);
    }

    public Task UpdateUsesAsync(IReadOnlyList<AlertUse> uses, CancellationToken ct)
    {
        database.UpdateRange(uses);
        return database.SaveAsync(ct);
    }

    public async Task<IReadOnlyList<AlertUse>> ListUsesAsync(Guid runId, CancellationToken ct) =>
        await database.AlertUses.Where(row => row.RunId == runId)
            .OrderBy(static row => row.Repository).ThenBy(static row => row.Source).ThenBy(static row => row.Tool).ToListAsync(ct);
}
