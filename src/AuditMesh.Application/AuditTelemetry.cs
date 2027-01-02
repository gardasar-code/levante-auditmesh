using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Text.Json;
using Levante.AuditMesh.Application.Agents;
using Levante.AuditMesh.Application.Runs;
using Levante.AuditMesh.Domain.Agents;
using Levante.AuditMesh.Domain.Runs;

namespace Levante.AuditMesh.Application;

/// <summary>
/// Spans and metrics of an audit. One audit is one trace: its first span is stored with the run, so work after a restart or a week later
/// still belongs to it. Values are identifiers, closed lists and numbers. Texts of code, agents, servers and errors never get here, and
/// labels of metrics are only what a closed list or the settings of the installation limit.
/// </summary>
public static class AuditTelemetry
{
    /// <summary>Name of the source of the spans and of the metrics.</summary>
    public const string Name = "Levante.AuditMesh";

    private static readonly ActivitySource Source = new(Name);
    private static readonly Meter Meter = new(Name);

    private static readonly Histogram<double> Tasks = Meter.CreateHistogram<double>("auditmesh.task.duration", "s", "Executions of tasks by stage and outcome.");
    private static readonly Histogram<double> Calls = Meter.CreateHistogram<double>("auditmesh.agent.call.duration", "s", "Calls of agents by provider and outcome.");
    private static readonly Counter<long> Tokens = Meter.CreateCounter<long>("auditmesh.agent.tokens", "{token}", "Tokens the providers reported.");
    private static readonly Histogram<double> Questions = Meter.CreateHistogram<double>("auditmesh.context.call.duration", "s", "Questions to external servers by status.");

    /// <summary>The first span of an audit. The request that asked for it stays in its own trace and is linked.</summary>
    public static Activity? StartRun(AuditRun run)
    {
        var caller = Activity.Current;
        Activity.Current = null;
        var activity = Source.StartActivity(ActivityKind.Internal, links: caller is null ? null : [new ActivityLink(caller.Context)], name: "audit.run");
        if (activity is null)
        {
            Activity.Current = caller;
            return null;
        }

        return activity.SetTag("auditmesh.run.id", run.Id).SetTag("auditmesh.workspace", run.Workspace.Value)
            .SetTag("auditmesh.run.mode", Label(run.Mode)).SetTag("auditmesh.run.trigger", Label(run.Trigger));
    }

    public static Activity? StartTask(ClaimedTask claimed)
    {
        ActivityContext.TryParse(claimed.Run.TraceParent, null, isRemote: true, out var parent);
        return Source.StartActivity($"audit.{Label(claimed.Task.Stage)}", ActivityKind.Consumer, parent)?
            .SetTag("auditmesh.run.id", claimed.Run.Id).SetTag("auditmesh.workspace", claimed.Run.Workspace.Value)
            .SetTag("auditmesh.task.id", claimed.Task.Id).SetTag("auditmesh.task.attempt", claimed.Task.Attempts);
    }

    /// <param name="activity">The span of the task.</param>
    /// <param name="stage">Its stage.</param>
    /// <param name="outcome">Null: another worker has the task.</param>
    /// <param name="error">Type of an unexpected error.</param>
    /// <param name="duration">Time of the execution.</param>
    public static void EndTask(Activity? activity, RunStage stage, TaskOutcome? outcome, string? error, TimeSpan duration)
    {
        var label = outcome is null ? "lost" : Label(outcome.GetType().Name);
        activity?.SetTag("auditmesh.outcome", label).SetTag("error.type", error);
        if (outcome is TaskOutcome.Failed or TaskOutcome.Retry or TaskOutcome.Blocked)
        {
            activity?.SetStatus(ActivityStatusCode.Error);
        }

        Tasks.Record(duration.TotalSeconds, new("stage", Label(stage)), new("outcome", label));
    }

    public static Activity? StartAcquire(string repository) => Source.StartActivity("source.acquire")?.SetTag("auditmesh.repository", repository);

    /// <summary>The names follow the conventions of OpenTelemetry for generative models. Questions and answers are not recorded.</summary>
    public static Activity? StartCall(AgentExecution execution) => Source.StartActivity($"invoke_agent {execution.Provider}", ActivityKind.Client)?
        .SetTag("gen_ai.operation.name", "invoke_agent").SetTag("gen_ai.provider.name", execution.Provider).SetTag("gen_ai.request.model", execution.RequestedModel)
        .SetTag("auditmesh.call.id", execution.Id).SetTag("auditmesh.prompt", $"{execution.Prompt}/{execution.PromptVersion}");

    public static void EndCall(Activity? activity, AgentExecution execution)
    {
        var outcome = execution.Failure is { } failure ? Label(failure) : "completed";
        activity?.SetTag("gen_ai.response.model", execution.Model).SetTag("auditmesh.provider.version", execution.ProviderVersion)
            .SetTag("gen_ai.usage.input_tokens", execution.InputTokens).SetTag("gen_ai.usage.output_tokens", execution.OutputTokens).SetTag("auditmesh.outcome", outcome);
        if (execution.Failure is not null)
        {
            activity?.SetTag("error.type", outcome).SetStatus(ActivityStatusCode.Error);
        }

        Calls.Record((execution.FinishedAt!.Value - execution.StartedAt).TotalSeconds, new("provider", execution.Provider), new("outcome", outcome));
        Tokens.Add(execution.InputTokens ?? 0, new("provider", execution.Provider), new("type", "input"));
        Tokens.Add(execution.OutputTokens ?? 0, new("provider", execution.Provider), new("type", "output"));
    }

    /// <summary>Only the kind of the error: its text can repeat what was not stored.</summary>
    public static void ExchangeLost(Exception exception) =>
        Activity.Current?.AddEvent(new ActivityEvent("exchange.lost", tags: new ActivityTagsCollection { ["error.type"] = exception.GetType().Name }));

    /// <param name="server">Its name in the settings.</param>
    /// <param name="capability">The approved name of the tool or the resource.</param>
    public static Activity? StartQuestion(string server, string capability) => Source.StartActivity("context.ask", ActivityKind.Client)?
        .SetTag("auditmesh.context.server", server).SetTag("auditmesh.context.capability", capability);

    public static void EndQuestion(Activity? activity, ContextStatus status, TimeSpan duration)
    {
        activity?.SetTag("auditmesh.outcome", Label(status));
        if (status != ContextStatus.Received)
        {
            activity?.SetStatus(ActivityStatusCode.Error);
        }

        Questions.Record(duration.TotalSeconds, new KeyValuePair<string, object?>("status", Label(status)));
    }

    public static string Label<T>(T value)
        where T : struct, Enum => Label(value.ToString());

    /// <summary>"RateLimit" → "rate_limit".</summary>
    private static string Label(string name) => JsonNamingPolicy.SnakeCaseLower.ConvertName(name);
}
