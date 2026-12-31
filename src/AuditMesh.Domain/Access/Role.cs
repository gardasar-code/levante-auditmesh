namespace Levante.AuditMesh.Domain.Access;

/// <summary>What a caller may do. Every role includes the previous one.</summary>
public enum Role
{
    Viewer = 1,
    Reviewer = 2,
    Operator = 3,
    Admin = 4,
}
