using Levante.AuditMesh.Application.Planning;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Graph;
using Levante.AuditMesh.Domain.Runs;
using Microsoft.EntityFrameworkCore;

namespace Levante.AuditMesh.Persistence.Postgres;

internal sealed class PostgresPlanStore(AuditMeshDbContext database) : IPlanStore
{
    public Task AddAsync(AuditPlan plan, CancellationToken ct)
    {
        database.AddRange(plan.Units);
        database.AddRange(plan.Gaps);
        database.AddRange(plan.Edges);
        database.AddRange(plan.Context);
        return database.SaveAsync(ct);
    }

    public async Task<IReadOnlyList<AnalysisUnit>> ListUnitsAsync(Guid runId, CancellationToken ct) =>
        await database.Units.Where(row => row.RunId == runId).OrderByDescending(static row => row.Risk).ThenBy(static row => row.Key).ToListAsync(ct);

    public Task<AnalysisUnit?> FindUnitAsync(Guid runId, string key, CancellationToken ct) =>
        database.Units.FirstOrDefaultAsync(row => row.RunId == runId && row.Key == key, ct);

    public async Task<IReadOnlyList<GraphEdge>> ListEdgesAsync(Guid runId, CancellationToken ct) =>
        await database.Edges.Where(row => row.RunId == runId).OrderBy(static row => row.Key).ToListAsync(ct);

    public async Task<IReadOnlyList<CoverageGap>> ListGapsAsync(Guid runId, CancellationToken ct) =>
        await database.Gaps.Where(row => row.RunId == runId)
            .OrderBy(static row => row.Repository).ThenBy(static row => row.Kind).ThenBy(static row => row.Reason).ToListAsync(ct);

    public async Task<IReadOnlyList<ContextCall>> ListContextAsync(Guid runId, CancellationToken ct) =>
        await database.ContextCalls.Where(row => row.RunId == runId)
            .OrderBy(static row => row.Server).ThenBy(static row => row.Capability).ThenBy(static row => row.Arguments).ToListAsync(ct);

    public Task SetUnitStatusAsync(Guid runId, string key, UnitStatus status, string? reason, CancellationToken ct) =>
        database.Units.Where(row => row.RunId == runId && row.Key == key).ExecuteUpdateAsync(
            set => set.SetProperty(static row => row.Status, status).SetProperty(static row => row.Reason, reason), ct);

    public async Task<IReadOnlySet<string>> ListCheckedAsync(WorkspaceId workspace, RepositoryId repository, CancellationToken ct) =>
        await database.Units
            .Where(row => row.Repository == repository && row.Status == UnitStatus.Checked
                && database.Runs.WithResults().Any(run => run.Id == row.RunId && run.Workspace == workspace)
                && !database.Candidates.Unanswered().Any(claim => claim.RunId == row.RunId && claim.UnitKey == row.Key))
            .Select(static row => row.ContentHash).Distinct().ToHashSetAsync(ct);
}
