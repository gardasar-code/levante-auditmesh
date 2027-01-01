using System.Text;
using System.Text.RegularExpressions;
using Levante.AuditMesh.Application.Agents;

namespace Levante.AuditMesh.Application.Reproduction;

/// <summary>A test written by an agent, version 1. It is untrusted code and runs only in a sandbox.</summary>
public sealed partial record TestProposal
{
    public const int CurrentVersion = 1;
    public const int MaxCodeBytes = 32 * 1024;

    public required int SchemaVersion { get; init; }

    /// <summary>What the test shows, or why there is none.</summary>
    public required string Reason { get; init; }

    /// <summary>False: a test cannot show this defect here.</summary>
    public required bool Feasible { get; init; }

    /// <summary>Only the name. The directory comes from the settings.</summary>
    public string? FileName { get; init; }

    public string? Code { get; init; }

    /// <summary>Name of the test that uses the same code without the trigger. It has to pass, otherwise the other one proves nothing.</summary>
    public string? ControlTest { get; init; }

    /// <summary>Name of the test that expects the correct behavior and fails because of the defect.</summary>
    public string? DefectTest { get; init; }

    public static TestProposal Parse(string json)
    {
        var answer = AgentAnswer.Parse<TestProposal>(json);
        AgentAnswer.Require(answer.SchemaVersion == CurrentVersion, "schemaVersion");
        AgentAnswer.Text(answer.Reason, "reason");
        if (answer.Feasible)
        {
            AgentAnswer.Require(answer.FileName is { } file && PlainName().IsMatch(file), "fileName");
            AgentAnswer.Require(!string.IsNullOrWhiteSpace(answer.Code) && Encoding.UTF8.GetByteCount(answer.Code) <= MaxCodeBytes, "code");
            AgentAnswer.Require(IsName(answer.ControlTest), "controlTest");
            AgentAnswer.Require(IsName(answer.DefectTest) && answer.DefectTest != answer.ControlTest, "defectTest");
        }

        return answer;
    }

    private static bool IsName(string? name) => !string.IsNullOrWhiteSpace(name) && name.Length <= 200 && !name.Any(char.IsControl);

    [GeneratedRegex("^[A-Za-z0-9_][A-Za-z0-9_.-]{0,99}\\z")]
    private static partial Regex PlainName();
}
