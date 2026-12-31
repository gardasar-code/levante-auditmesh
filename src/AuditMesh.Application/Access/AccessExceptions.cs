using Levante.AuditMesh.Domain.Access;

namespace Levante.AuditMesh.Application.Access;

/// <summary>The object does not exist or the caller may not know that it does. The message is the same on purpose.</summary>
public sealed class ObjectNotFoundException() : Exception("The object was not found.");

/// <summary>The caller sees the object but may not do this with it.</summary>
public sealed class AccessForbiddenException(string message) : Exception(message)
{
    public AccessForbiddenException(AccessRight right)
        : this($"The right '{right}' is required.")
    {
    }
}
