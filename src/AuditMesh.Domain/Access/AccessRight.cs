namespace Levante.AuditMesh.Domain.Access;

/// <summary>One kind of action. A use case names the right it needs, never a role.</summary>
public enum AccessRight
{
    Read,
    TriageFindings,
    ManageRuns,
    ManageSchedules,

    /// <summary>Providers, connections, configuration and policy.</summary>
    Administer,
}
