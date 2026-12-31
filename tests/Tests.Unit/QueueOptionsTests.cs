using Levante.AuditMesh.Application.Runs;

namespace Levante.AuditMesh.Tests.Unit;

public sealed class QueueOptionsTests
{
    public static TheoryData<int, QueueOptions> Values => new()
    {
        { 0, new QueueOptions() },
        { 0, new QueueOptions { Workers = 0, AgentLimit = 1, WorkspaceLimit = 1, MaxWaitingRuns = 1, Lease = TimeSpan.FromSeconds(5) } },
        { 1, new QueueOptions { Workers = 65 } },
        { 1, new QueueOptions { AgentLimit = 0 } },
        { 1, new QueueOptions { WorkspaceLimit = 0 } },
        { 1, new QueueOptions { MaxWaitingRuns = 0 } },
        { 1, new QueueOptions { Lease = TimeSpan.FromSeconds(4) } },
        { 2, new QueueOptions { Workers = -1, PollDelay = TimeSpan.Zero } },
    };

    [Theory]
    [MemberData(nameof(Values))]
    public void Should_Say_What_Is_Wrong_When_A_Limit_Makes_No_Sense(int problems, QueueOptions options) => Assert.Equal(problems, options.Validate().Count());

    [Fact]
    public void Should_Compare_Only_What_All_Processes_Share()
    {
        var options = new QueueOptions();

        Assert.Equal(options.Shared, (options with { Workers = 8, PollDelay = TimeSpan.FromSeconds(3) }).Shared);
        Assert.NotEqual(options.Shared, (options with { AgentLimit = 8 }).Shared);
        Assert.NotEqual(options.Shared, (options with { WorkspaceLimit = 2 }).Shared);
    }
}
