namespace Levante.AuditMesh.Domain;

/// <summary>Points of view of an audit.</summary>
public static class AuditProfiles
{
    public const string Correctness = "correctness";
    public const string Reliability = "reliability";
    public const string Contracts = "contracts";
    public const string Security = "security";

    public static IReadOnlyList<string> All { get; } = [Correctness, Reliability, Contracts, Security];
}
