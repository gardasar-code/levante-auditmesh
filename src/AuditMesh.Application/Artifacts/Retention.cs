using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Findings;

namespace Levante.AuditMesh.Application.Artifacts;

public sealed record RetentionOptions
{
    /// <summary>How long reports and evidence are kept (ADR-011). A change concerns what is saved after it.</summary>
    public int EvidenceDays { get; init; } = 180;

    /// <summary>How long questions and answers of agents are kept (ADR-039). They contain source code, so 0 keeps none and is the default.</summary>
    public int ExchangeDays { get; init; }

    public bool KeepsExchanges => ExchangeDays > 0;

    public IEnumerable<string> Validate()
    {
        if (EvidenceDays is < 1 or > 3650)
        {
            yield return "Retention: EvidenceDays has to be from 1 to 3650.";
        }

        if (ExchangeDays is < 0 or > 30)
        {
            yield return "Retention: ExchangeDays has to be from 0 to 30. 0 keeps no questions and answers of agents.";
        }
    }
}

public interface IRetentionStore
{
    /// <summary>Files that expired before the given moment and that no finding needs. The oldest first.</summary>
    Task<IReadOnlyList<(WorkspaceId Workspace, string Sha256)>> ListExpiredAsync(DateTimeOffset before, int limit, CancellationToken ct);

    /// <summary>Removes the file with the given action and marks the row, unless somebody saved or needs the content again in the meantime.</summary>
    /// <param name="workspace">The workspace of the file.</param>
    /// <param name="sha256">Its address.</param>
    /// <param name="now">The present moment.</param>
    /// <param name="remove">False: the file is in use.</param>
    /// <param name="ct">Cancellation.</param>
    Task<bool> RemoveAsync(WorkspaceId workspace, string sha256, DateTimeOffset now, Func<EvidenceArtifact, bool> remove, CancellationToken ct);
}

/// <summary>Removes files whose time is over. The row stays, so a reader learns that there was evidence and that it is gone.</summary>
public sealed class RetentionService(IRetentionStore store, IArtifactFiles files, TimeProvider time)
{
    /// <summary>A file is written before the transaction that refers to it, so a fresh one is left alone.</summary>
    private static readonly TimeSpan Grace = TimeSpan.FromDays(1);

    private const int Batch = 500;

    /// <returns>Number of removed files.</returns>
    public async Task<int> RemoveExpiredAsync(CancellationToken ct)
    {
        var now = time.GetUtcNow();
        var removed = 0;
        foreach (var (workspace, sha256) in await store.ListExpiredAsync(now, Batch, ct))
        {
            if (await store.RemoveAsync(workspace, sha256, now, artifact => files.Remove(artifact.Workspace, artifact.Sha256, now - Grace), ct))
            {
                removed++;
            }
        }

        return removed;
    }
}
