namespace Levante.AuditMesh.Domain.Access;

/// <summary>One kind of action. A use case names the right it needs, never a role.</summary>
public enum AccessRight
{
    Read,
    TriageFindings,
    ManageRuns,
    ManageSchedules,

    /// <summary>State of the installation in numbers: who keeps audits running has to see why they do not.</summary>
    ReadSystem,

    /// <summary>Sends texts about findings to a system outside.</summary>
    Publish,

    /// <summary>Writes a repair into a branch of a repository.</summary>
    Remediate,

    /// <summary>Providers, connections, configuration and policy.</summary>
    Administer,
}
