using Levante.AuditMesh.Application.Agents;
using Levante.AuditMesh.Domain.Agents;
using Levante.AuditMesh.Domain.Findings;
using Microsoft.EntityFrameworkCore;

namespace Levante.AuditMesh.Persistence.Postgres;

internal sealed class PostgresAgentStore(AuditMeshDbContext database) : IAgentExecutionStore, ICandidateStore
{
    public Task AddAsync(AgentExecution execution, CancellationToken ct)
    {
        database.Add(execution);
        return database.SaveAsync(ct);
    }

    public Task AddAsync(IReadOnlyList<Candidate> candidates, CancellationToken ct)
    {
        database.AddRange(candidates);
        return database.SaveAsync(ct);
    }

    public async Task<IReadOnlyList<Candidate>> ListAsync(Guid runId, CancellationToken ct) =>
        await database.Candidates.Where(row => row.RunId == runId).OrderBy(static row => row.UnitKey).ThenBy(static row => row.Id).ToListAsync(ct);
}
