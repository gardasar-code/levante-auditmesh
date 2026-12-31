using Levante.AuditMesh.Application.Agents;
using Levante.AuditMesh.Application.Runs;
using Levante.AuditMesh.Domain.Agents;
using Levante.AuditMesh.Domain.Findings;
using Microsoft.EntityFrameworkCore;

namespace Levante.AuditMesh.Persistence.Postgres;

internal sealed class PostgresAgentStore(AuditMeshDbContext database) : IAgentCallStore, ICandidateStore
{
    private const string Lock = "agents";

    public Task<TaskOutcome?> AdmitAsync(AgentExecution execution, DateTimeOffset lostBefore, Func<AgentLedger, AgentAdmission> decide, CancellationToken ct) => database.InTransactionAsync(
        async token =>
        {
            // One lock for all providers: a run can use several of them within one budget.
            await database.LockAsync(Lock, token);
            var today = new DateTimeOffset(execution.StartedAt.UtcDateTime.Date, TimeSpan.Zero);
            var run = database.Executions.Where(row => row.RunId == execution.RunId);
            var day = database.Executions.Where(row => row.Provider == execution.Provider && row.StartedAt >= today);
            var admission = decide(new AgentLedger(
                await FindStateAsync(execution.Provider, token),
                await database.Executions.CountAsync(row => row.Provider == execution.Provider && row.FinishedAt == null && row.StartedAt > lostBefore, token),
                await run.CountAsync(token),
                await run.SumAsync(static row => row.CountedTokens, token),
                await day.CountAsync(token),
                await day.SumAsync(static row => row.CountedTokens, token)));
            if (admission.Refusal is null)
            {
                database.Add(execution);
                await SaveStateAsync(admission.State, token);
            }

            return admission.Refusal;
        },
        ct);

    public Task FinishAsync(AgentExecution execution, Func<ProviderState?, ProviderState?> change, CancellationToken ct) => database.InTransactionAsync(
        async token =>
        {
            await database.LockAsync(Lock, token);
            var before = await FindStateAsync(execution.Provider, token);
            var after = change(before);
            _ = execution.Failure is AgentFailureKind.Busy or AgentFailureKind.NoExecutor ? database.Remove(execution) : database.Update(execution);
            await SaveStateAsync(after == before ? null : after, token);
            return true;
        },
        ct);

    public async Task<IReadOnlyList<ProviderState>> ListStatesAsync(CancellationToken ct) => await database.ProviderStates.OrderBy(static row => row.Provider).ToListAsync(ct);

    public Task ResetAsync(IReadOnlyCollection<string> providers, CancellationToken ct) => database.ProviderStates.Where(row => providers.Contains(row.Provider)).ExecuteDeleteAsync(ct);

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

    private Task<ProviderState?> FindStateAsync(string provider, CancellationToken ct) => database.ProviderStates.FirstOrDefaultAsync(row => row.Provider == provider, ct);

    private async Task SaveStateAsync(ProviderState? state, CancellationToken ct)
    {
        if (state is not null)
        {
            _ = await database.ProviderStates.AnyAsync(row => row.Provider == state.Provider, ct) ? database.Update(state) : database.Add(state);
        }

        await database.SaveAsync(ct);
    }
}
