using Levante.AuditMesh.Application.Queries;

namespace Levante.AuditMesh.Application.Workers;

/// <summary>Decides whether a process may take work. Doubt means no: work that waits is better than work done twice or lost.</summary>
public sealed class WorkerAdmission(IWorkerStore store, ISystemReader system, IStorageMark mark, TimeProvider time)
{
    /// <summary>Quartz takes a process for dead when its clock is about seven seconds away.</summary>
    public static readonly TimeSpan MaxClockDifference = TimeSpan.FromSeconds(5);

    public async Task<WorkerProblem?> FindProblemAsync(CancellationToken ct)
    {
        // The table of the processes can be missing in an older schema, so this comes first.
        if (!(await system.GetSchemaAsync(ct)).Current)
        {
            return WorkerProblem.SchemaDifferent;
        }

        var before = time.GetUtcNow();
        var theirs = await store.ReadClockAsync(ct);
        var ours = before + ((time.GetUtcNow() - before) / 2);
        if ((theirs - ours).Duration() > MaxClockDifference)
        {
            return WorkerProblem.ClockWrong;
        }

        try
        {
            var found = await mark.ReadOrCreateAsync(ct);
            return await store.AgreeOnStorageAsync(found, ct) == found ? null : WorkerProblem.StorageDifferent;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return WorkerProblem.StorageDifferent;
        }
    }
}
