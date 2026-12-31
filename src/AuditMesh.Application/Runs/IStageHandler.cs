using Levante.AuditMesh.Domain.Runs;

namespace Levante.AuditMesh.Application.Runs;

/// <summary>
/// The work of one stage. It can be started again after a crash, so everything it writes goes into
/// <see cref="TaskOutcome.Completed.Commit"/> or is idempotent.
/// </summary>
public interface IStageHandler
{
    RunStage Stage { get; }

    Task<TaskOutcome> ExecuteAsync(ClaimedTask task, CancellationToken ct);
}
