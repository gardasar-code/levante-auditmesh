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

    public Task<Candidate?> FindAsync(Guid runId, Guid id, CancellationToken ct) =>
        database.Candidates.FirstOrDefaultAsync(row => row.RunId == runId && row.Id == id, ct);

    public Task UpdateAsync(Candidate candidate, CancellationToken ct)
    {
        database.Update(candidate);
        return database.SaveAsync(ct);
    }

    public async Task<IReadOnlyList<Candidate>> ListAsync(Guid runId, CancellationToken ct) =>
        await database.Candidates.Where(row => row.RunId == runId).OrderBy(static row => row.UnitKey).ThenBy(static row => row.Id).ToListAsync(ct);
}
