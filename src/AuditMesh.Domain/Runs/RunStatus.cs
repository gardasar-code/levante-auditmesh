namespace Levante.AuditMesh.Domain.Runs;

/// <summary>State of an audit run.</summary>
public enum RunStatus
{
    Queued,
    Running,

    /// <summary>Waits for a known moment, for example a quota reset. Continues without an operator.</summary>
    Deferred,

    /// <summary>Waits for an operator, for example because a credential was revoked.</summary>
    Blocked,

    /// <summary>Finished, but some planned work was not done. The report lists it.</summary>
    Partial,

    /// <summary>All planned work was done. It does not mean that the code has no defects.</summary>
    Succeeded,
    Failed,
    Cancelled,
}
