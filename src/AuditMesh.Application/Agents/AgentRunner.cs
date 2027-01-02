using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Levante.AuditMesh.Application.Runs;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Domain.Agents;

namespace Levante.AuditMesh.Application.Agents;

/// <summary>Calls of agents and what is known about their providers. Every method is one transaction, and they go one after another.</summary>
public interface IAgentCallStore
{
    /// <summary>Records the call before it is made, unless <paramref name="decide"/> refuses it. After a crash it still counts.</summary>
    Task<TaskOutcome?> AdmitAsync(AgentExecution execution, DateTimeOffset lostBefore, Func<AgentLedger, AgentAdmission> decide, CancellationToken ct);

    /// <summary>A call that never reached the agent is forgotten.</summary>
    Task FinishAsync(AgentExecution execution, Func<ProviderState?, ProviderState?> change, CancellationToken ct);

    Task<IReadOnlyList<ProviderState>> ListStatesAsync(CancellationToken ct);

    /// <summary>The next call tries again, whatever was known before.</summary>
    Task ResetAsync(IReadOnlyCollection<string> providers, CancellationToken ct);
}

/// <summary>Calls the agent the settings name for a role, records the call and turns every failure into an answer for the queue.</summary>
public sealed class AgentRunner(IEnumerable<IAgentProvider> providers, IAgentCallStore calls, ExchangeKeeper exchanges, AgentOptions options, TimeProvider time)
{
    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(15);

    /// <summary>A call that began earlier and has no end belongs to a worker that disappeared.</summary>
    private static readonly TimeSpan Lost = Timeout + TimeSpan.FromMinutes(5);

    /// <summary>The evidence with as much documentation as the model can read, and the question made of it.</summary>
    /// <typeparam name="T">The answer.</typeparam>
    public (EvidenceSet Shown, string Question, bool Fits) Fit<T>(AgentChoice agent, AgentInstructions instructions, EvidenceSet evidence, Func<EvidenceSet, string> render) =>
        evidence.Fit(AgentBudget.Room(options.For(agent.Provider), instructions.Text, AgentAnswer.Schema<T>()), render);

    /// <param name="task">The task that needs the answer.</param>
    /// <param name="settings">Settings of the run.</param>
    /// <param name="agent">Who is asked.</param>
    /// <param name="instructions">What to do.</param>
    /// <param name="evidence">Rendered evidence.</param>
    /// <param name="schemaVersion">Version of the answer.</param>
    /// <param name="profileVersion">Version of the profile, for an analysis.</param>
    /// <param name="parse">Reads the answer, throws <see cref="MalformedAnswerException"/>.</param>
    /// <param name="ct">Stops the call.</param>
    public async Task<(T? Answer, TaskOutcome? Failure)> AskAsync<T>(
        ClaimedTask task, WorkspaceSettings settings, AgentChoice agent, AgentInstructions instructions, string evidence, int schemaVersion, int? profileVersion,
        Func<string, T> parse, CancellationToken ct)
        where T : class
    {
        if (providers.FirstOrDefault(item => item.Id == agent.Provider) is not { } provider)
        {
            return (null, new TaskOutcome.Blocked($"The provider '{agent.Provider}' is not enabled in this installation."));
        }

        var request = new AgentRequest
        {
            Id = Guid.CreateVersion7(),
            RunId = task.Run.Id,
            Instructions = instructions,
            Evidence = evidence,
            OutputSchema = AgentAnswer.Schema<T>(),
            Model = agent.Model,
            Timeout = Timeout,
        };
        var started = time.GetUtcNow();
        var execution = new AgentExecution
        {
            Id = request.Id,
            RunId = task.Run.Id,
            Stage = task.Task.Stage,
            TaskKey = task.Task.Key,
            Provider = agent.Provider,
            RequestedModel = agent.Model,
            Prompt = instructions.Prompt,
            PromptVersion = instructions.Version,
            InstructionsHash = instructions.Hash,
            EvidenceHash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(evidence))),
            ProfileVersion = profileVersion,
            SchemaVersion = schemaVersion,
            StartedAt = started,
            CountedTokens = provider.UsesModel ? AgentBudget.Estimate(instructions.Text, evidence, request.OutputSchema) : 0,
        };
        var refusal = await calls.AdmitAsync(
            execution, started - Lost, ledger => AgentBudget.Decide(ledger, execution.Stage, execution.CountedTokens, settings.Limits, options.For(agent.Provider), started), ct);
        if (refusal is not null)
        {
            return (null, refusal);
        }

        using var activity = AuditTelemetry.StartCall(execution);
        Call call;
        try
        {
            call = await CallAsync(provider, request, ct);
        }
        catch (Exception exception)
        {
            // What was sent is paid for, also when nobody waits for the answer any more.
            await FinishAsync(activity, execution, new Call(null, null, null, new AgentEvent.Failed(exception is OperationCanceledException ? AgentFailureKind.Cancelled : AgentFailureKind.Unavailable)), CancellationToken.None);
            throw;
        }

        T? answer = null;
        string? problem = null;
        if (call.Failure is null)
        {
            try
            {
                answer = parse(call.Output!);
            }
            catch (MalformedAnswerException exception)
            {
                problem = exception.Message;
                call = call with { Failure = new AgentEvent.Failed(AgentFailureKind.Malformed) };
            }
        }

        // An agent that was not started got no question.
        if (call.Failure?.Kind is not (AgentFailureKind.Busy or AgentFailureKind.NoExecutor or AgentFailureKind.NotIsolated))
        {
            execution = execution with { Exchange = await exchanges.KeepAsync(task.Run, request, call.Output, ct) };
        }

        var state = await FinishAsync(activity, execution, call, ct);
        return call.Failure is { } failure ? (null, Outcome(task, failure, problem, state)) : (answer, null);
    }

    private static async Task<Call> CallAsync(IAgentProvider agent, AgentRequest request, CancellationToken ct)
    {
        using var limited = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limited.CancelAfter(request.Timeout);
        var call = new Call(null, null, null, new AgentEvent.Failed(AgentFailureKind.Unavailable));
        try
        {
            await foreach (var item in agent.ExecuteAsync(request, limited.Token))
            {
                switch (item)
                {
                    case AgentEvent.Started started:
                        call = call with { Started = started };
                        break;
                    case AgentEvent.UsageChanged usage:
                        call = call with { Usage = usage.Usage };
                        break;
                    case AgentEvent.Output when call.Output is not null:
                        return call with { Failure = new AgentEvent.Failed(AgentFailureKind.Malformed) };
                    case AgentEvent.Output output:
                        call = call with { Output = output.Json };
                        break;
                    case AgentEvent.Failed failed:
                        return call with { Failure = failed };
                    case AgentEvent.Completed:
                        return call with { Failure = call.Output is null ? new AgentEvent.Failed(AgentFailureKind.Malformed) : null };
                }
            }

            // The stream broke off: an answer without the end is not an answer.
            return call;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return call with { Failure = new AgentEvent.Failed(AgentFailureKind.Timeout) };
        }
    }

    private async Task<ProviderState?> FinishAsync(Activity? activity, AgentExecution execution, Call call, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        execution = execution with
        {
            ProviderVersion = call.Started?.ProviderVersion,
            Model = call.Started?.Model,
            FinishedAt = now,
            Failure = call.Failure?.Kind,
            InputTokens = call.Usage?.InputTokens,
            CachedInputTokens = call.Usage?.CachedInputTokens,
            OutputTokens = call.Usage?.OutputTokens,
            CountedTokens = AgentBudget.Count(call.Usage, call.Failure?.Kind, execution.CountedTokens),
        };
        AuditTelemetry.EndCall(activity, execution);
        ProviderState? changed = null;
        await calls.FinishAsync(execution, state => changed = ProviderCircuit.After(state, execution, call.Failure?.RetryAt, now, Random.Shared.NextDouble()), ct);
        return changed;
    }

    private TaskOutcome Outcome(ClaimedTask task, AgentEvent.Failed failure, string? problem, ProviderState? state) => failure.Kind switch
    {
        AgentFailureKind.NotIsolated => new TaskOutcome.Blocked("The executor cannot run the agent: a recipe, a credential or the isolation is missing."),
        AgentFailureKind.Authentication or AgentFailureKind.Unsupported => new TaskOutcome.Blocked(AgentBudget.Text(failure.Kind)),
        AgentFailureKind.TooLong => new TaskOutcome.Failed(AgentBudget.Text(failure.Kind)),
        AgentFailureKind.Refusal => new TaskOutcome.Failed("The model declined the task."),
        AgentFailureKind.Malformed => new TaskOutcome.Retry(problem ?? "The agent gave no complete answer.", QueueProcessor.Backoff(task.Task)),
        AgentFailureKind.Busy => new TaskOutcome.Deferred(AgentBudget.Text(failure.Kind), time.GetUtcNow() + AgentBudget.PlaceDelay),
        AgentFailureKind.Quota or AgentFailureKind.RateLimit or AgentFailureKind.NoExecutor when state?.RetryAt is { } retryAt => new TaskOutcome.Deferred(AgentBudget.Text(failure.Kind), retryAt),
        // The attempt counts: the question itself can be the reason, and it must not come back forever.
        AgentFailureKind.Timeout => new TaskOutcome.Retry("The agent did not answer in time.", QueueProcessor.Backoff(task.Task)),
        _ => new TaskOutcome.Retry("The agent is not available.", QueueProcessor.Backoff(task.Task)),
    };

    private sealed record Call(AgentEvent.Started? Started, AgentUsage? Usage, string? Output, AgentEvent.Failed? Failure);
}
