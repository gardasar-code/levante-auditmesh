namespace Levante.AuditMesh.Application.Access;

/// <summary>Where a request came from. It is recorded and never widens the access.</summary>
public enum AccessChannel
{
    Rest,
    Mcp,

    /// <summary>The scheduler and the workers.</summary>
    Internal,
}
