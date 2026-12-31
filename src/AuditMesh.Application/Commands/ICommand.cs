using Levante.AuditMesh.Application.Access;

namespace Levante.AuditMesh.Application.Commands;

/// <summary>A request that changes state. The same command arrives from REST, the portal, MCP and the scheduler.</summary>
public interface ICommand
{
    /// <summary>Stable name for the audit trail and for the idempotency record.</summary>
    static abstract string Name { get; }

    /// <summary>Chosen by the caller. A repeated key with the same content returns the first result.</summary>
    string IdempotencyKey { get; }

    /// <summary>What the audit trail shows as the subject, for example <c>workspace/run</c>. No free text from the caller.</summary>
    string Subject { get; }

    /// <summary>Throws when the caller may not do this.</summary>
    void Authorize(AccessContext access);
}
