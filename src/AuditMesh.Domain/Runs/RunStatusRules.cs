namespace Levante.AuditMesh.Domain.Runs;

/// <summary>Which changes of a run status are allowed.</summary>
public static class RunStatusRules
{
    public static bool IsFinal(this RunStatus status) =>
        status is RunStatus.Partial or RunStatus.Succeeded or RunStatus.Failed or RunStatus.Cancelled;

    public static bool CanChangeTo(this RunStatus from, RunStatus to) => from switch
    {
        RunStatus.Queued => to is RunStatus.Running or RunStatus.Deferred or RunStatus.Blocked or RunStatus.Cancelled,
        RunStatus.Running => to is not RunStatus.Running,
        RunStatus.Deferred or RunStatus.Blocked => to is RunStatus.Queued or RunStatus.Failed or RunStatus.Cancelled,
        _ => false,
    };
}
