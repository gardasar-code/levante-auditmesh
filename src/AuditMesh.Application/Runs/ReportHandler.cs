using Levante.AuditMesh.Application.Planning;
using Levante.AuditMesh.Domain.Runs;

namespace Levante.AuditMesh.Application.Runs;

/// <summary>Ends a run and says whether everything was looked at.</summary>
public sealed class ReportHandler(IPlanStore plans) : IStageHandler
{
    public RunStage Stage => RunStage.Report;

    public async Task<TaskOutcome> ExecuteAsync(ClaimedTask task, CancellationToken ct)
    {
        var units = (await plans.ListUnitsAsync(task.Run.Id, ct)).Count(static unit => unit.Status is UnitStatus.Deferred or UnitStatus.Failed);
        var files = (await plans.ListGapsAsync(task.Run.Id, ct)).Where(static gap => gap.Kind == GapKind.Deferred).Sum(static gap => gap.Files);
        return new TaskOutcome.Completed(Gap: units + files == 0 ? null : $"Not checked: {units} unit(s) and {files} more file(s).");
    }
}
