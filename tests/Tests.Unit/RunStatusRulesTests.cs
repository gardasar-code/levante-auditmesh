using Levante.AuditMesh.Domain.Runs;

namespace Levante.AuditMesh.Tests.Unit;

public sealed class RunStatusRulesTests
{
    [Theory]
    [InlineData(RunStatus.Queued, RunStatus.Running)]
    [InlineData(RunStatus.Running, RunStatus.Queued)]
    [InlineData(RunStatus.Running, RunStatus.Partial)]
    [InlineData(RunStatus.Deferred, RunStatus.Queued)]
    [InlineData(RunStatus.Blocked, RunStatus.Cancelled)]
    public void Should_Allow_The_Change_When_The_Run_Can_Continue(RunStatus from, RunStatus to) =>
        Assert.True(from.CanChangeTo(to));

    [Theory]
    [InlineData(RunStatus.Queued, RunStatus.Succeeded)]
    [InlineData(RunStatus.Deferred, RunStatus.Succeeded)]
    [InlineData(RunStatus.Blocked, RunStatus.Running)]
    [InlineData(RunStatus.Running, RunStatus.Running)]
    public void Should_Refuse_The_Change_When_It_Skips_Work(RunStatus from, RunStatus to) =>
        Assert.False(from.CanChangeTo(to));

    [Fact]
    public void Should_Never_Change_When_The_Status_Is_Final()
    {
        var statuses = Enum.GetValues<RunStatus>();

        Assert.All(statuses.Where(RunStatusRules.IsFinal), from =>
            Assert.DoesNotContain(statuses, to => from.CanChangeTo(to)));
    }
}
