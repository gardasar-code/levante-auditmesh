using System.Security.Cryptography;
using System.Text;
using Levante.AuditMesh.Application.Runs;
using Levante.AuditMesh.Domain.Agents;

namespace Levante.AuditMesh.Application.Agents;

public interface IAgentExecutionStore
{
    Task AddAsync(AgentExecution execution, CancellationToken ct);
}

/// <summary>Calls the agent of the workspace, records the call and turns every failure into an answer for the queue.</summary>
public sealed class AgentRunner(IEnumerable<IAgentProvider> providers, IAgentExecutionStore executions, TimeProvider time)
{
    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan UnknownQuota = TimeSpan.FromHours(1);

    /// <param name="task">The task that needs the answer.</param>
    /// <param name="provider">Name from the settings.</param>
    /// <param name="instructions">What to do.</param>
    /// <param name="evidence">Rendered evidence.</param>
    /// <param name="schemaVersion">Version of the answer.</param>
    /// <param name="profileVersion">Version of the profile, for an analysis.</param>
    /// <param name="parse">Reads the answer, throws <see cref="MalformedAnswerException"/>.</param>
    /// <param name="ct">Stops the call.</param>
    public async Task<(T? Answer, TaskOutcome? Failure)> AskAsync<T>(
        ClaimedTask task, string provider, AgentInstructions instructions, string evidence, int schemaVersion, int? profileVersion, Func<string, T> parse, CancellationToken ct)
        where T : class
    {
        if (providers.FirstOrDefault(item => item.Id == provider) is not { } agent)
        {
            return (null, new TaskOutcome.Blocked($"The provider '{provider}' is not available in this installation."));
        }

        var request = new AgentRequest
        {
            Id = Guid.CreateVersion7(),
            Instructions = instructions,
            Evidence = evidence,
            OutputSchema = AgentAnswer.Schema<T>(),
            Timeout = Timeout,
        };
        var started = time.GetUtcNow();
        var call = await CallAsync(agent, request, ct);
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

        await executions.AddAsync(
            new AgentExecution
            {
                Id = request.Id,
                RunId = task.Run.Id,
                Stage = task.Task.Stage,
                TaskKey = task.Task.Key,
                Provider = provider,
                ProviderVersion = call.Started?.ProviderVersion,
                Model = call.Started?.Model,
                Prompt = instructions.Prompt,
                PromptVersion = instructions.Version,
                InstructionsHash = instructions.Hash,
                EvidenceHash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(evidence))),
                ProfileVersion = profileVersion,
                SchemaVersion = schemaVersion,
                StartedAt = started,
                FinishedAt = time.GetUtcNow(),
                Failure = call.Failure?.Kind,
                InputTokens = call.Usage?.InputTokens,
                CachedInputTokens = call.Usage?.CachedInputTokens,
                OutputTokens = call.Usage?.OutputTokens,
            },
            ct);
        return call.Failure is { } failure ? (null, Outcome(task, failure, problem)) : (answer, null);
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

    private TaskOutcome Outcome(ClaimedTask task, AgentEvent.Failed failure, string? problem) => failure.Kind switch
    {
        AgentFailureKind.NotIsolated => new TaskOutcome.Blocked("The executor cannot run the agent in isolation."),
        AgentFailureKind.Authentication => new TaskOutcome.Blocked("The account of the provider was not accepted."),
        AgentFailureKind.Quota => new TaskOutcome.Deferred("The quota of the provider is used up.", failure.RetryAt ?? (time.GetUtcNow() + UnknownQuota)),
        AgentFailureKind.RateLimit => new TaskOutcome.Deferred(
            "The provider asks to slow down.", failure.RetryAt ?? (time.GetUtcNow() + QueueProcessor.Backoff(task.Task) + TimeSpan.FromMinutes(1))),
        AgentFailureKind.Refusal => new TaskOutcome.Failed("The model declined the task."),
        AgentFailureKind.Malformed => new TaskOutcome.Retry(problem ?? "The agent gave no complete answer.", QueueProcessor.Backoff(task.Task)),
        AgentFailureKind.Timeout => new TaskOutcome.Retry("The agent did not answer in time.", QueueProcessor.Backoff(task.Task)),
        _ => new TaskOutcome.Retry("The agent is not available.", QueueProcessor.Backoff(task.Task)),
    };

    private sealed record Call(AgentEvent.Started? Started, AgentUsage? Usage, string? Output, AgentEvent.Failed? Failure);
}
