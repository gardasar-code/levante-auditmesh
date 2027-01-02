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

    /// <summary>What was asked for in a fixed word, for example the new status. No free text from the caller.</summary>
    /// <remarks>Implement it explicitly: a public property would be a part of the content that is hashed and that a person approves.</remarks>
    string? Detail => null;

    /// <summary>Throws when the caller may not do this.</summary>
    void Authorize(AccessContext access);
}

/// <summary>A result that has a page: the audit that was started, the finding of a repair.</summary>
public interface ICommandResult
{
    /// <summary>For the audit trail.</summary>
    Guid Reference { get; }
}
