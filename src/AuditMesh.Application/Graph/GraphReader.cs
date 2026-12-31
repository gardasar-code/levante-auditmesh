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
public sealed record GraphView(
    IReadOnlyList<GraphEdge> Edges, IReadOnlyList<IReadOnlyList<RepositoryId>> Cycles, IReadOnlyDictionary<RepositoryId, int> Impact);

/// <summary>
/// Reads the graph of a run. A link with a repository outside the scope is left out before anything is computed, so neither a cycle nor
/// a distance tells about it.
/// </summary>
public sealed class GraphReader(IRunStore runs, IPlanStore plans)
{
    public const int MaxDepth = 5;

    public async Task<GraphView> ReadAsync(AccessContext access, WorkspaceId workspace, Guid runId, RepositoryId? changed, int depth, CancellationToken ct)
    {
        access.Demand(AccessRight.Read, workspace, changed is { } asked ? [asked] : []);
        var run = await runs.FindAsync(workspace, runId, ct);
        if (run is null || !run.Repositories.Any(repository => access.CanSee(workspace, repository)))
        {
            throw new ObjectNotFoundException();
        }

        List<GraphEdge> edges = [.. (await plans.ListEdgesAsync(runId, ct)).Where(edge => CanSee(edge.Consumer) && CanSee(edge.Provider))];
        return new GraphView(
            edges,
            GraphWalk.Cycles(edges),
            changed is { } repository ? GraphWalk.Impact(edges, [repository], Math.Clamp(depth, 1, MaxDepth)) : new Dictionary<RepositoryId, int>());

        bool CanSee(RepositoryId? repository) => repository is null || access.CanSee(workspace, repository.Value);
    }
}
