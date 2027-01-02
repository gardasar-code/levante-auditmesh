using Levante.AuditMesh.Application.Access;
using Levante.AuditMesh.Application.Planning;
using Levante.AuditMesh.Application.Runs;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Access;
using Levante.AuditMesh.Domain.Graph;

namespace Levante.AuditMesh.Application.Graph;

/// <param name="Edges">Links between repositories the caller can see.</param>
/// <param name="Cycles">Repositories that depend on each other.</param>
/// <param name="Impact">Consumers of the asked repository and their distance.</param>
/// <param name="AfterUpgrade">Those of them that the change reaches only after an upgrade of a package.</param>
public sealed record RunGraph(
    IReadOnlyList<GraphEdge> Edges, IReadOnlyList<IReadOnlyList<RepositoryId>> Cycles, IReadOnlyDictionary<RepositoryId, int> Impact,
    IReadOnlySet<RepositoryId> AfterUpgrade);

/// <summary>
/// Reads the graph of a run. A link with a repository outside the scope is left out before anything is computed, so neither a cycle nor
/// a distance tells about it.
/// </summary>
public sealed class GraphReader(IRunStore runs, IPlanStore plans)
{
    public const int MaxDepth = 5;

    public async Task<RunGraph> ReadAsync(AccessContext access, WorkspaceId workspace, Guid runId, RepositoryId? changed, int depth, CancellationToken ct)
    {
        access.Demand(AccessRight.Read, workspace, changed is { } asked ? [asked] : []);
        var run = await runs.FindAsync(workspace, runId, ct);
        if (run is null || !run.Repositories.Any(repository => access.CanSee(workspace, repository)))
        {
            throw new ObjectNotFoundException();
        }

        List<GraphEdge> edges = [.. (await plans.ListEdgesAsync(runId, ct)).Where(edge => CanSee(edge.Consumer) && CanSee(edge.Provider))];
        if (changed is not { } repository)
        {
            return new RunGraph(edges, GraphWalk.Cycles(edges), new Dictionary<RepositoryId, int>(), new HashSet<RepositoryId>());
        }

        // Who is reached now keeps that distance, also when a shorter way needs an upgrade.
        var now = GraphWalk.Impact(edges, [repository], Math.Clamp(depth, 1, MaxDepth));
        var later = GraphWalk.Impact(edges, [repository], Math.Clamp(depth, 1, MaxDepth), upgraded: true).Where(item => !now.ContainsKey(item.Key)).ToDictionary();
        return new RunGraph(edges, GraphWalk.Cycles(edges), now.Concat(later).ToDictionary(), later.Keys.ToHashSet());

        bool CanSee(RepositoryId? repository) => repository is null || access.CanSee(workspace, repository.Value);
    }
}
