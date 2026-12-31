namespace Levante.AuditMesh.Application.Commands;

public sealed class InvalidCommandException(string message) : Exception(message);

/// <summary>Too much waits already. The same request can be sent again later.</summary>
public sealed class QueueFullException(int limit) : Exception($"{limit} audits of this workspace are waiting already. Try again when some of them have begun.");

/// <summary>The key was already used by the same caller for a different request.</summary>
public sealed class IdempotencyConflictException()
    : Exception("The idempotency key was already used for a different request.");

/// <summary>The object changed after the caller read it.</summary>
public sealed class VersionConflictException(long expected, long actual)
    : Exception($"The object has version {actual}, the request expected {expected}.")
{
    public long Actual { get; } = actual;

    public static void ThrowIfDifferent(long expected, long actual)
    {
        if (expected != actual)
        {
            throw new VersionConflictException(expected, actual);
        }
    }
}
