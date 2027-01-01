using Levante.AuditMesh.Application.Agents;

namespace Levante.AuditMesh.Application.Repairs;

/// <summary>Replaces whole lines of one file.</summary>
/// <param name="Path">A file of the evidence.</param>
/// <param name="StartLine">First replaced line.</param>
/// <param name="EndLine">Last replaced line.</param>
/// <param name="Lines">The new lines without line breaks. Empty: the old ones are removed.</param>
public sealed record RepairEdit(string Path, int StartLine, int EndLine, IReadOnlyList<string> Lines);

/// <summary>A repair written by an agent, version 1. It is untrusted: <see cref="PatchBuilder"/> decides whether it is a patch.</summary>
public sealed record RepairProposal
{
    public const int CurrentVersion = 1;

    public required int SchemaVersion { get; init; }

    /// <summary>What the change does, or why there is none.</summary>
    public required string Reason { get; init; }

    /// <summary>False: there is no safe small repair.</summary>
    public required bool Feasible { get; init; }

    public required IReadOnlyList<RepairEdit> Edits { get; init; }

    public static RepairProposal Parse(string json)
    {
        var answer = AgentAnswer.Parse<RepairProposal>(json);
        AgentAnswer.Require(answer.SchemaVersion == CurrentVersion, "schemaVersion");
        AgentAnswer.Text(answer.Reason, "reason");
        AgentAnswer.Require(answer.Feasible == answer.Edits.Count > 0, "edits");
        // The serializer checks properties and not the items of a list.
        AgentAnswer.Require(answer.Edits.All(static edit => edit is not null && edit.Lines.All(static line => line is not null)), "edits");
        return answer;
    }
}
