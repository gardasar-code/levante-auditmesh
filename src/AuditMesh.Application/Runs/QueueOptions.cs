namespace Levante.AuditMesh.Application.Runs;

public sealed record QueueOptions
{
    /// <summary>Tasks executed at the same time by one process.</summary>
    public int Workers { get; init; } = 2;

    /// <summary>Tasks that use an agent, in all processes together.</summary>
    public int AgentLimit { get; init; } = 2;

    /// <summary>Tasks of one workspace at the same time, in all processes together. Null: no limit of its own.</summary>
    public int? WorkspaceLimit { get; init; }

    /// <summary>Audits of one workspace that wait. One more is refused instead of being forgotten in a long queue.</summary>
    public int MaxWaitingRuns { get; init; } = 100;

    public TimeSpan Lease { get; init; } = TimeSpan.FromMinutes(1);

    public TimeSpan TaskTimeout { get; init; } = TimeSpan.FromMinutes(20);

    public TimeSpan PollDelay { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>What all processes of an installation have to agree about, in a form that can be compared.</summary>
    public string Shared => string.Create(
        System.Globalization.CultureInfo.InvariantCulture, $"agents={AgentLimit} workspace={WorkspaceLimit} waiting={MaxWaitingRuns} lease={Lease.TotalSeconds}");

    public IEnumerable<string> Validate()
    {
        if (Workers is < 0 or > 64)
        {
            yield return "Queue:Workers: from 0 to 64.";
        }

        if (AgentLimit < 1 || WorkspaceLimit < 1 || MaxWaitingRuns < 1)
        {
            yield return "Queue: AgentLimit, WorkspaceLimit and MaxWaitingRuns are at least 1.";
        }

        // Three renewals have to fit into it, also on a slow database.
        if (Lease < TimeSpan.FromSeconds(5) || TaskTimeout <= TimeSpan.Zero || PollDelay <= TimeSpan.Zero)
        {
            yield return "Queue: Lease is at least 5 seconds, TaskTimeout and PollDelay are longer than nothing.";
        }
    }
}

/// <summary>Limits of a claim, counted over all processes.</summary>
/// <param name="Agents">Tasks that use an agent.</param>
/// <param name="Workspace">Tasks of one workspace. Null: no limit.</param>
public sealed record ClaimLimits(int Agents, int? Workspace = null);
