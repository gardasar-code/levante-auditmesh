using Levante.AuditMesh.Application.Agents;
using Levante.AuditMesh.Application.Runs;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Domain.Agents;
using Levante.AuditMesh.Domain.Runs;

namespace Levante.AuditMesh.Tests.Unit.Agents;

public sealed class AgentBudgetTests
{
    private static readonly DateTimeOffset Now = new(2026, 3, 1, 22, 0, 0, TimeSpan.Zero);
    private static readonly AgentLedger Unused = new(null, 0, 0, 0, 0, 0);
    private static readonly LimitSettings Run = new() { MaxCalls = 10, MaxTokens = 1_000 };
    private static readonly ProviderLimits Account = new() { MaxConcurrent = 2, MaxCallsPerDay = 20, MaxTokensPerDay = 5_000 };

    [Fact]
    public void Should_Admit_When_Nothing_Is_Used_Up() => Assert.Equal(new AgentAdmission(null), Decide(Unused));

    [Fact]
    public void Should_Wait_For_A_Place_When_The_Provider_Is_Busy() =>
        Assert.Equal(Now.AddSeconds(15), Assert.IsType<TaskOutcome.Deferred>(Decide(Unused with { Active = 2 }).Refusal).Until);

    [Theory]
    [InlineData(RunStage.Analyze, 7, 0, true)]
    [InlineData(RunStage.Verify, 7, 0, false)]
    [InlineData(RunStage.Verify, 10, 0, true)]
    [InlineData(RunStage.Analyze, 0, 601, true)]
    [InlineData(RunStage.Analyze, 0, 600, false)]
    [InlineData(RunStage.Verify, 0, 900, false)]
    [InlineData(RunStage.Verify, 0, 901, true)]
    public void Should_Keep_A_Part_For_The_Checks_When_The_Budget_Of_The_Run_Runs_Out(RunStage stage, int calls, long tokens, bool refused)
    {
        var refusal = Decide(Unused with { RunCalls = calls, RunTokens = tokens }, stage).Refusal;

        Assert.Equal(refused, refusal is TaskOutcome.Failed { OverBudget: true });
        Assert.Equal(refused, refusal is not null);
    }

    [Theory]
    [InlineData(20, 0)]
    [InlineData(0, 4_901)]
    public void Should_Wait_For_The_Next_Day_When_The_Account_Is_Used_Up(int calls, long tokens) =>
        Assert.Equal(
            new DateTimeOffset(2026, 3, 2, 0, 0, 0, TimeSpan.Zero),
            Assert.IsType<TaskOutcome.Deferred>(Decide(Unused with { DayCalls = calls, DayTokens = tokens }).Refusal).Until);

    [Fact]
    public void Should_Not_Wait_For_Ever_When_One_Question_Is_Larger_Than_A_Day() =>
        Assert.IsType<TaskOutcome.Blocked>(AgentBudget.Decide(Unused, RunStage.Verify, 6_000, new LimitSettings(), Account, Now).Refusal);

    [Fact]
    public void Should_Let_One_Call_Try_When_The_Pause_Is_Over()
    {
        var state = new ProviderState { Provider = "p", Reason = AgentFailureKind.Quota, RetryAt = Now, Failures = 1, ChangedAt = Now.AddHours(-1) };

        var admission = Decide(Unused with { State = state });

        Assert.Null(admission.Refusal);
        Assert.IsType<TaskOutcome.Deferred>(Decide(Unused with { State = admission.State }).Refusal);
    }

    [Fact]
    public void Should_Need_An_Operator_When_The_Account_Was_Not_Accepted() =>
        Assert.IsType<TaskOutcome.Blocked>(Decide(Unused with { State = After(null, AgentFailureKind.Authentication) }).Refusal);

    [Fact]
    public void Should_Count_What_Was_Reported_Otherwise_The_Estimate()
    {
        Assert.Equal(30, AgentBudget.Count(new AgentUsage(20, 5, 10), null, 500));
        Assert.Equal(500, AgentBudget.Count(new AgentUsage(20, null, null), AgentFailureKind.Timeout, 500));
        Assert.Equal(900, AgentBudget.Count(new AgentUsage(900, null, null), null, 500));
        Assert.Equal(500, AgentBudget.Count(null, AgentFailureKind.Cancelled, 500));
        Assert.Equal(0, AgentBudget.Count(null, AgentFailureKind.Quota, 500));
        Assert.Equal(0, AgentBudget.Count(null, AgentFailureKind.Busy, 500));
        Assert.Equal(0, AgentBudget.Count(null, AgentFailureKind.NoExecutor, 500));
        Assert.Equal(16_003, AgentBudget.Estimate("12345", "ёё"));
    }

    [Fact]
    public void Should_Believe_The_Named_Moment_Only_When_It_Makes_Sense()
    {
        Assert.Equal(Now.AddHours(5), After(null, AgentFailureKind.Quota, Now.AddHours(5))!.RetryAt);
        Assert.Equal(Now.AddHours(1), After(null, AgentFailureKind.Quota)!.RetryAt);
        Assert.Equal(Now.AddHours(1), After(null, AgentFailureKind.Quota, Now.AddHours(-1))!.RetryAt);
        Assert.Equal(Now.AddDays(8), After(null, AgentFailureKind.Quota, Now.AddYears(1))!.RetryAt);
        Assert.Equal(Now.AddMinutes(1), After(null, AgentFailureKind.RateLimit, Now)!.RetryAt);
    }

    [Fact]
    public void Should_Wait_Longer_When_The_Provider_Keeps_Slowing_Down()
    {
        ProviderState? state = null;
        List<double> pauses = [];
        for (var call = 0; call < 7; call++)
        {
            state = After(state, AgentFailureKind.RateLimit);
            pauses.Add((state!.RetryAt!.Value - Now).TotalMinutes);
        }

        Assert.Equal([1, 2, 4, 8, 16, 30, 30], pauses);
    }

    [Fact]
    public void Should_Stop_The_Calls_When_The_Provider_Failed_Five_Times_In_A_Row()
    {
        ProviderState? state = null;
        for (var call = 0; call < 4; call++)
        {
            state = After(state, AgentFailureKind.Timeout);
            Assert.Null(state!.Reason);
        }

        Assert.Equal(0, After(state, null)!.Failures);
        state = After(state, AgentFailureKind.Unavailable);
        Assert.Equal((AgentFailureKind.Unavailable, Now.AddMinutes(5)), (state!.Reason, state.RetryAt));
        Assert.Equal(Now.AddMinutes(10), After(state, AgentFailureKind.Unavailable)!.RetryAt);
    }

    [Fact]
    public void Should_Look_Again_Soon_When_The_Executor_Is_Not_There()
    {
        ProviderState? state = null;
        List<double> pauses = [];
        for (var call = 0; call < 7; call++)
        {
            state = After(state, AgentFailureKind.NoExecutor);
            pauses.Add((state!.RetryAt!.Value - Now).TotalSeconds);
        }

        Assert.Equal([15, 30, 60, 120, 240, 480, 600], pauses);
        Assert.Null(After(state, null)!.Reason);
    }

    [Fact]
    public void Should_Not_Change_The_State_When_The_Call_Says_Nothing_About_The_Provider()
    {
        var state = After(null, AgentFailureKind.Quota);

        Assert.Same(state, After(state, AgentFailureKind.NotIsolated));
        Assert.Same(state, After(state, AgentFailureKind.Busy));
        Assert.Same(state, After(state, AgentFailureKind.Cancelled));
        Assert.Null(After(null, null));
        // Began before the quota ended.
        Assert.Same(state, ProviderCircuit.After(state, Call(null, Now.AddMinutes(-1)), null, Now, 0));
        // The model answered, only not what was asked for.
        Assert.Null(After(state, AgentFailureKind.Malformed)!.Reason);
        Assert.Null(After(state, AgentFailureKind.Refusal)!.Reason);
    }

    [Fact]
    public void Should_Name_The_Provider_When_A_Limit_Makes_No_Sense()
    {
        Assert.Contains("Agents:Limits:fake", Assert.Single(new AgentOptions { Limits = { ["fake"] = new ProviderLimits { MaxConcurrent = 0 }, ["codex"] = new ProviderLimits() } }.Validate()));
        Assert.Contains("Agents:Limits:codex", Assert.Single(new AgentOptions { Limits = { ["codex"] = new ProviderLimits { ContextTokens = 4096 } } }.Validate()));
        Assert.Contains("'other'", Assert.Single(new AgentOptions { Enabled = ["other"] }.Validate()));
    }

    [Fact]
    public void Should_Plan_Smaller_Units_When_The_Model_Reads_Less()
    {
        var limits = new LimitSettings();

        Assert.Equal(limits.MaxUnitBytes, AgentBudget.Narrow(limits, [new ProviderLimits()]).MaxUnitBytes);
        Assert.Equal(limits.MaxUnitBytes, AgentBudget.Narrow(limits, [new ProviderLimits { ContextTokens = 1_000_000 }]).MaxUnitBytes);
        Assert.Equal(74_304, AgentBudget.Narrow(limits, [new ProviderLimits { ContextTokens = 65_536 }, new ProviderLimits { ContextTokens = 200_000 }, new ProviderLimits()]).MaxUnitBytes);
        Assert.True(AgentBudget.Room(new ProviderLimits { ContextTokens = 65_536 }, "Rules") > 74_304 * 1.9);
        Assert.Null(AgentBudget.Room(new ProviderLimits(), "Rules"));
    }

    [Fact]
    public void Should_Need_To_Know_How_Much_The_Model_Reads_When_The_Provider_Can_Cut_A_Question()
    {
        Assert.Contains("ContextTokens is required", Assert.Single(new AgentOptions { Enabled = [ProviderCatalog.ModelServer] }.Validate()));
        Assert.Empty(new AgentOptions { Enabled = [ProviderCatalog.ModelServer], Limits = { [ProviderCatalog.ModelServer] = new ProviderLimits { ContextTokens = 32_768 } } }.Validate());
    }

    [Fact]
    public void Should_Not_Send_The_Question_When_It_Is_Longer_Than_The_Model_Reads()
    {
        var account = Account with { ContextTokens = 32_768 };

        Assert.IsType<TaskOutcome.Failed>(AgentBudget.Decide(Unused, RunStage.Analyze, 32_769, new LimitSettings(), account, Now).Refusal);
        Assert.IsNotType<TaskOutcome.Failed>(AgentBudget.Decide(Unused, RunStage.Analyze, 32_768, new LimitSettings(), account, Now).Refusal);
    }

    private static AgentAdmission Decide(AgentLedger ledger, RunStage stage = RunStage.Analyze) => AgentBudget.Decide(ledger, stage, 100, Run, Account, Now);

    private static ProviderState? After(ProviderState? state, AgentFailureKind? failure, DateTimeOffset? retryAt = null) => ProviderCircuit.After(state, Call(failure, Now), retryAt, Now, 0);

    private static AgentExecution Call(AgentFailureKind? failure, DateTimeOffset started) => new()
    {
        Id = Guid.CreateVersion7(),
        RunId = Guid.CreateVersion7(),
        Stage = RunStage.Analyze,
        TaskKey = "u",
        Provider = "p",
        Prompt = "p",
        PromptVersion = 1,
        InstructionsHash = "h",
        EvidenceHash = "h",
        SchemaVersion = 1,
        StartedAt = started,
        Failure = failure,
    };
}
