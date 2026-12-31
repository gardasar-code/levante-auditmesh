using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Levante.AuditMesh.Application.Agents;
using Levante.AuditMesh.Domain.Agents;
using Levante.AuditMesh.Infrastructure.Execution;
using Levante.AuditMesh.Sandbox;

namespace Levante.AuditMesh.Infrastructure.Agents;

/// <summary>
/// A command-line agent in a sandbox of the executor. The recipe has the name of the provider. The agent gets files and no tools: its
/// instructions, the question, the schema and the name of the model.
/// </summary>
public abstract class SandboxedAgent(string id, SandboxClient sandbox) : IAgentProvider
{
    public string Id => id;

    /// <summary>Asks the executor about the recipe. The program is not started: its version is known only when the executor manages it.</summary>
    /// <exception cref="SandboxException">The agent cannot run.</exception>
    public async Task<AgentCapabilities> ProbeAsync(CancellationToken ct)
    {
        var recipe = await sandbox.FindRecipeAsync(id, ct) ?? throw new SandboxException(SandboxFailure.Unavailable, $"The executor has no recipe '{id}'.");
        return recipe.Problem is null
            ? new AgentCapabilities(
                recipe.Runtime?.Version,
                StructuredOutput: true,
                Usage: true,
                recipe.Runtime is { } runtime
                    ? new AgentRuntime(
                        runtime.Policy, runtime.Previous, runtime.Updating,
                        [.. runtime.Events.Select(static item => new AgentRuntimeEvent(item.At, JsonNamingPolicy.CamelCase.ConvertName(item.Kind.ToString()), item.Version, item.Detail))])
                    : null)
            : throw new SandboxException(SandboxFailure.Unavailable, recipe.Problem);
    }

    public async IAsyncEnumerable<AgentEvent> ExecuteAsync(AgentRequest request, [EnumeratorCancellation] CancellationToken ct)
    {
        List<InputFile> files =
        [
            new("instructions.md", Encoding.UTF8.GetBytes(request.Instructions.Text)),
            new("question.json", Encoding.UTF8.GetBytes(request.Evidence)),
            new("schema.json", Encoding.UTF8.GetBytes(request.OutputSchema)),
            new("model.txt", Encoding.UTF8.GetBytes(request.Model ?? string.Empty)),
        ];
        var output = CreateOutput();
        AgentEvent.Started? started = null;
        SandboxEvent.Finished? finished = null;
        AgentFailureKind? refused = null;
        await using var events = sandbox.RunAsync(request.Id, id, files, ct, request.RunId).GetAsyncEnumerator(ct);
        while (finished is null && refused is null)
        {
            try
            {
                if (!await events.MoveNextAsync())
                {
                    break;
                }

                switch (events.Current)
                {
                    case SandboxEvent.Output line:
                        output.Read(line.Line);
                        break;
                    case SandboxEvent.Finished end:
                        finished = end;
                        break;
                }
            }
            catch (SandboxException exception)
            {
                refused = exception.Failure switch
                {
                    SandboxFailure.Unavailable => AgentFailureKind.NotIsolated,
                    SandboxFailure.Busy => AgentFailureKind.Busy,
                    SandboxFailure.Stopped => AgentFailureKind.NoExecutor,
                    _ => AgentFailureKind.Unavailable,
                };
            }

            var current = new AgentEvent.Started(output.Version, output.Model);
            if (output.Version is not null && current != started)
            {
                started = current;
                yield return current;
            }
        }

        // Failed calls cost tokens too.
        if (output.Usage is { } usage)
        {
            yield return new AgentEvent.UsageChanged(usage);
        }

        if ((refused ?? Failure(finished?.Outcome)) is { } kind)
        {
            yield return new AgentEvent.Failed(kind);
        }
        else if (output.Failure is { } failure)
        {
            yield return failure;
        }
        else if (finished!.ExitCode != 0 || !output.IsComplete)
        {
            yield return new AgentEvent.Failed(AgentFailureKind.Unavailable);
        }
        else
        {
            // Without an answer the end alone tells the caller that something is missing.
            if (output.Answer is { } answer)
            {
                yield return new AgentEvent.Output(answer);
            }

            yield return new AgentEvent.Completed();
        }
    }

    private protected abstract AgentOutput CreateOutput();

    private static AgentFailureKind? Failure(SandboxOutcome? outcome) => outcome switch
    {
        SandboxOutcome.Exited => null,
        SandboxOutcome.TimedOut => AgentFailureKind.Timeout,
        SandboxOutcome.TooMuchOutput => AgentFailureKind.Malformed,
        _ => AgentFailureKind.Unavailable,
    };
}

/// <summary>What a program printed so far. Its texts are untrusted: they only choose between known failures and are never repeated.</summary>
internal abstract class AgentOutput
{
    public string? Version { get; protected set; }

    /// <summary>Only if the program names it.</summary>
    public string? Model { get; protected set; }

    public AgentUsage? Usage { get; protected set; }

    public string? Answer { get; protected set; }

    public AgentEvent.Failed? Failure { get; protected set; }

    /// <summary>The program said itself that the answer is finished.</summary>
    public bool IsComplete { get; protected set; }

    /// <summary>One line of the standard output is one JSON object.</summary>
    public virtual void Read(string line)
    {
        try
        {
            using var document = JsonDocument.Parse(line);
            Read(document.RootElement);
        }
        // A property of another type than expected is as wrong as broken JSON.
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or KeyNotFoundException or FormatException)
        {
            Failure = new AgentEvent.Failed(AgentFailureKind.Malformed);
        }
    }

    protected abstract void Read(JsonElement item);

    protected static long? Number(JsonElement item, string name) => item.TryGetProperty(name, out var value) && value.ValueKind != JsonValueKind.Null ? value.GetInt64() : null;

    protected static string? Text(JsonElement item, string name) => item.TryGetProperty(name, out var value) && value.ValueKind != JsonValueKind.Null ? value.GetString() : null;
}
