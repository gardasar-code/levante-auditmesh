using Levante.AuditMesh.Application.Runs;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Runs;

namespace Levante.AuditMesh.Tests.Unit.Runs;

public sealed class RunProgressTests
{
    private static readonly AuditRun Run = new()
    {
        Id = Guid.CreateVersion7(),
        Workspace = WorkspaceId.Parse("shop"),
        Repositories = [],
        Mode = RunMode.Full,
        Trigger = RunTrigger.Manual,
        TriggerKey = "one",
        RequestedBy = "test",
        Configuration = "{}",
        ConfigurationHash = "x",
        CreatedAt = DateTimeOffset.UnixEpoch,
        Status = RunStatus.Running,
    };

    [Fact]
    public void Should_Name_The_Gap_And_The_First_Failure_When_Both_Exist()
    {
        AuditTask[] tasks = [Create(RunStage.Report, "all"), Create(RunStage.Analyze, "b", "Refused."), Create(RunStage.Analyze, "a", "Malformed answer.")];

        foreach (var order in (AuditTask[][])[tasks, [.. tasks.Reverse()]])
        {
            var run = RunProgress.Decide(Run, order, "Not checked: 5 unit(s) and 0 more file(s).", DateTimeOffset.UnixEpoch).Run;
            Assert.Equal((RunStatus.Partial, "Not checked: 5 unit(s) and 0 more file(s). 2 task(s) failed: Malformed answer."), (run.Status, run.StatusReason));
        }
    }

    private static AuditTask Create(RunStage stage, string key, string? error = null) => new()
    {
        Id = Guid.CreateVersion7(),
        RunId = Run.Id,
        Stage = stage,
        Key = key,
        Input = "{}",
        AvailableAt = DateTimeOffset.UnixEpoch,
        Status = error is null ? AuditTaskStatus.Completed : AuditTaskStatus.Failed,
        Error = error,
    };
}
