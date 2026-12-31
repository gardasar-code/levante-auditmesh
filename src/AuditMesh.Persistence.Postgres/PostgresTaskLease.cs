using Levante.AuditMesh.Application.Runs;
using Levante.AuditMesh.Domain.Runs;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Levante.AuditMesh.Persistence.Postgres;

internal sealed class PostgresTaskLease(IServiceScopeFactory scopes, TimeProvider time) : ITaskLease
{
    public async Task<LeaseState> RenewAsync(AuditTask task, TimeSpan lease, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<AuditMeshDbContext>();
        var renewed = await database.Tasks
            .Where(row => row.Id == task.Id && row.Fencing == task.Fencing && row.Status == AuditTaskStatus.Leased)
            .ExecuteUpdateAsync(set => set.SetProperty(static row => row.LeaseExpiresAt, time.GetUtcNow() + lease), ct);
        return renewed == 0 ? LeaseState.Lost
            : await database.Runs.AnyAsync(row => row.Id == task.RunId && row.CancelRequested, ct) ? LeaseState.CancelRequested
            : LeaseState.Held;
    }
}
