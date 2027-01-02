using System.Text;
using Levante.AuditMesh.Application.Runs;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Domain.Agents;
using Levante.AuditMesh.Domain.Runs;

namespace Levante.AuditMesh.Application.Agents;

/// <summary>Limits of the account of a provider, for all runs together. They belong to the installation, not to a workspace.</summary>
public sealed record ProviderLimits
{
    public int MaxConcurrent { get; init; } = 2;

    /// <summary>A day begins at midnight UTC.</summary>
    public int MaxCallsPerDay { get; init; } = 1_000;

    public long MaxTokensPerDay { get; init; } = 10_000_000;

    /// <summary>
    /// What the model reads and writes in one call. A longer question is not sent, and its files are reported as not checked. Null: the
    /// provider refuses it itself.
    /// </summary>
    public int? ContextTokens { get; init; }
}

public sealed record AgentOptions
{
    /// <summary>
    /// Real agents of this installation. Empty by default: they send source code to their vendor, and the settings of a workspace alone
    /// must not be enough for that.
    /// </summary>
    public IReadOnlyList<string> Enabled { get; init; } = [];

    public Dictionary<string, ProviderLimits> Limits { get; init; } = [];

    public ProviderLimits For(string provider) => Limits.GetValueOrDefault(provider) ?? new ProviderLimits();

    public IEnumerable<string> Validate() =>
    [
        .. Limits.Keys.Concat(Enabled).Except(ProviderCatalog.Ids).Select(static name => $"Agents: there is no provider '{name}'."),
        .. Limits
            .Where(static item => item.Value is not { MaxConcurrent: >= 1 and <= 64, MaxCallsPerDay: >= 1, MaxTokensPerDay: >= 1, ContextTokens: null or >= AgentBudget.LeastContext })
            .Select(static item => $"Agents:Limits:{item.Key}: MaxConcurrent is from 1 to 64, ContextTokens at least {AgentBudget.LeastContext}, the other limits at least 1."),
        .. Enabled.Where(name => ProviderCatalog.Find(name)?.Has(ProviderGap.TruncationNotReported) == true && For(name).ContextTokens is null)
            .Select(static name => $"Agents:Limits:{name}:ContextTokens is required: the provider can cut a long question without a word."),
    ];
}

/// <summary>What was used so far. Calls that run now and calls without a report count with their estimate.</summary>
/// <param name="State">Null: nothing is known about the provider.</param>
/// <param name="Active">Calls of the provider that run now.</param>
/// <param name="RunCalls">Calls of the run, with every provider.</param>
/// <param name="RunTokens">Tokens of the run, with every provider.</param>
/// <param name="DayCalls">Calls of the provider today.</param>
/// <param name="DayTokens">Tokens of the provider today.</param>
public sealed record AgentLedger(ProviderState? State, int Active, int RunCalls, long RunTokens, int DayCalls, long DayTokens);

/// <param name="Refusal">Why the call must not be made. Null: it is recorded and can start.</param>
/// <param name="State">The state to store. Null: it stays as it is.</param>
public sealed record AgentAdmission(TaskOutcome? Refusal, ProviderState? State = null);

/// <summary>Decides before a call whether it may be made. A pure function: the store holds the lock and applies the answer.</summary>
public static class AgentBudget
{
    /// <summary>What an answer can add. The programs have no limit for it.</summary>
    private const long AnswerTokens = 16_000;

    /// <summary>Below it there is no room for a question.</summary>
    internal const int LeastContext = 24_000;

    /// <summary>The rest of the budget of a run is kept for the checks: a candidate without a check is worth nothing.</summary>
    private const double AnalysisShare = 0.7;

    internal static readonly TimeSpan PlaceDelay = TimeSpan.FromSeconds(15);

    /// <summary>One call tries whether the provider works again. The others wait for its answer.</summary>
    private static readonly TimeSpan TrialTime = TimeSpan.FromMinutes(2);

    /// <summary>An upper estimate for a reservation. It is never shown as usage.</summary>
    public static long Estimate(params ReadOnlySpan<string> texts)
    {
        var bytes = 0L;
        foreach (var text in texts)
        {
            bytes += Encoding.UTF8.GetByteCount(text);
        }

        return (bytes / 3) + AnswerTokens;
    }

    /// <summary>How many bytes of evidence a question can have.</summary>
    public static long? Room(ProviderLimits account, params ReadOnlySpan<string> others) =>
        account.ContextTokens is { } tokens ? Math.Max(0, (tokens - Estimate(others)) * 3) : null;

    /// <summary>
    /// A unit that the model cannot read would be planned, refused and reported as not checked. Half of a question is for the code: line numbers,
    /// what the compiler says and the instructions need the rest.
    /// </summary>
    public static LimitSettings Narrow(LimitSettings limits, IEnumerable<ProviderLimits> accounts) =>
        accounts.Min(static account => account.ContextTokens) is { } tokens
            ? limits with { MaxUnitBytes = (int)Math.Clamp((tokens - AnswerTokens) * 3 / 2, 1, limits.MaxUnitBytes) }
            : limits;

    /// <summary>What a finished call counts for the limits.</summary>
    public static long Count(AgentUsage? usage, AgentFailureKind? failure, long estimate) => (usage, failure) switch
    {
        ({ InputTokens: { } input, OutputTokens: { } output }, _) => input + output,
        // The provider refused before the model saw anything.
        (null, AgentFailureKind.NotIsolated or AgentFailureKind.Busy or AgentFailureKind.NoExecutor or AgentFailureKind.Authentication or AgentFailureKind.Quota or AgentFailureKind.RateLimit
            or AgentFailureKind.Unsupported or AgentFailureKind.TooLong) => 0,
        _ => Math.Max(estimate, (usage?.InputTokens ?? 0) + (usage?.OutputTokens ?? 0)),
    };

    public static AgentAdmission Decide(AgentLedger ledger, RunStage stage, long estimate, LimitSettings run, ProviderLimits account, DateTimeOffset now)
    {
        var state = ledger.State;
        if (state?.Reason is { } reason)
        {
            if (state.RetryAt is not { } retryAt)
            {
                return new AgentAdmission(new TaskOutcome.Blocked("The account of the provider was not accepted."));
            }

            if (retryAt > now)
            {
                return new AgentAdmission(new TaskOutcome.Deferred(Text(reason), retryAt));
            }
        }

        if (estimate > account.ContextTokens)
        {
            return new AgentAdmission(new TaskOutcome.Failed(Text(AgentFailureKind.TooLong)));
        }

        if (ledger.Active >= account.MaxConcurrent)
        {
            return new AgentAdmission(new TaskOutcome.Deferred("All places of the provider are taken.", now + PlaceDelay));
        }

        var share = stage == RunStage.Analyze ? AnalysisShare : 1;
        if (ledger.RunCalls + 1 > run.MaxCalls * share || ledger.RunTokens + estimate > run.MaxTokens * share)
        {
            return new AgentAdmission(new TaskOutcome.Failed("The budget of the run (limits.maxCalls, limits.maxTokens) is used up.", OverBudget: true));
        }

        if (estimate > account.MaxTokensPerDay)
        {
            return new AgentAdmission(new TaskOutcome.Blocked("One question is larger than the daily limit of the provider."));
        }

        if (ledger.DayCalls + 1 > account.MaxCallsPerDay || ledger.DayTokens + estimate > account.MaxTokensPerDay)
        {
            return new AgentAdmission(new TaskOutcome.Deferred("The daily limit of the provider is used up.", new DateTimeOffset(now.UtcDateTime.Date.AddDays(1), TimeSpan.Zero)));
        }

        return new AgentAdmission(null, state?.Reason is null ? null : state with { RetryAt = now + TrialTime });
    }

    public static string Text(AgentFailureKind reason) => reason switch
    {
        AgentFailureKind.Quota => "The quota of the provider is used up.",
        AgentFailureKind.RateLimit => "The provider asks to slow down.",
        AgentFailureKind.Authentication => "The account of the provider was not accepted.",
        AgentFailureKind.Busy => "All places of the executor are taken.",
        AgentFailureKind.NoExecutor => "The executor is not available.",
        AgentFailureKind.Unsupported => "The provider does not know the model or a part of the request. Check the settings.",
        AgentFailureKind.TooLong => "The question is longer than the model reads.",
        _ => "The provider does not answer.",
    };
}

/// <summary>Holds calls back after a failure that the next call would only repeat.</summary>
public static class ProviderCircuit
{
    private const int FailuresToOpen = 5;

    private static readonly TimeSpan UnknownQuota = TimeSpan.FromHours(1);

    /// <summary>A moment further away is not believed.</summary>
    private static readonly TimeSpan LongestQuota = TimeSpan.FromDays(8);

    /// <param name="state">State before the call ended.</param>
    /// <param name="call">The finished call.</param>
    /// <param name="retryAt">The moment the provider named.</param>
    /// <param name="now">Current moment.</param>
    /// <param name="random">From 0 to 1, so that tasks do not come back together.</param>
    public static ProviderState? After(ProviderState? state, AgentExecution call, DateTimeOffset? retryAt, DateTimeOffset now, double random)
    {
        // A moment in the past would be an endless loop.
        retryAt = retryAt > now ? retryAt : null;
        switch (call.Failure)
        {
            // It says something about the executor or the caller and nothing about the provider.
            case AgentFailureKind.NotIsolated or AgentFailureKind.Busy or AgentFailureKind.Cancelled:
                return state;
            case AgentFailureKind.NoExecutor:
                return Open(now + Pause(TimeSpan.FromSeconds(15), Failures(), TimeSpan.FromMinutes(10)), Failures() + 1);
            case AgentFailureKind.Authentication:
                return Open(null, 1);
            case AgentFailureKind.Quota:
                var named = retryAt ?? (now + UnknownQuota);
                return Open(named > now + LongestQuota ? now + LongestQuota : named, 1);
            case AgentFailureKind.RateLimit:
                return Open(retryAt is { } moment && moment < now + LongestQuota ? moment : now + Pause(TimeSpan.FromMinutes(1), Failures(), TimeSpan.FromMinutes(30)), Failures() + 1);
            case AgentFailureKind.Unavailable or AgentFailureKind.Timeout:
                return IsNewer() ? state
                    : Failures() + 1 >= FailuresToOpen ? Open(now + Pause(TimeSpan.FromMinutes(5), Failures() + 1 - FailuresToOpen, TimeSpan.FromHours(1)), Failures() + 1)
                    : new ProviderState { Provider = call.Provider, Failures = Failures() + 1, ChangedAt = now };
            default:
                // An answer to a question from before the failure does not show that the provider works again.
                return state is null or { Reason: null, Failures: 0 } || IsNewer() ? state : new ProviderState { Provider = call.Provider, ChangedAt = now };
        }

        int Failures() => state?.Failures ?? 0;
        bool IsNewer() => state?.Reason is not null && state.ChangedAt > call.StartedAt;
        TimeSpan Pause(TimeSpan first, int step, TimeSpan longest) => TimeSpan.FromSeconds(Math.Min(longest.TotalSeconds, first.TotalSeconds * Math.Pow(2, Math.Min(step, 10))) * (1 + (random * 0.2)));
        ProviderState Open(DateTimeOffset? until, int failures) => new() { Provider = call.Provider, Reason = call.Failure, RetryAt = until, Failures = failures, ChangedAt = now };
    }
}
