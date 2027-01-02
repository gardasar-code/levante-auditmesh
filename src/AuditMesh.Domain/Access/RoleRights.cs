namespace Levante.AuditMesh.Domain.Access;

public static class RoleRights
{
    /// <summary>A right or a role that is not known here is denied.</summary>
    public static bool Allows(this Role role, AccessRight right)
    {
        Role? required = right switch
        {
            AccessRight.Read => Role.Viewer,
            AccessRight.TriageFindings => Role.Reviewer,
            AccessRight.ManageRuns or AccessRight.ManageSchedules or AccessRight.ReadSystem => Role.Operator,
            AccessRight.Publish or AccessRight.Remediate or AccessRight.Administer => Role.Admin,
            _ => null,
        };

        return Enum.IsDefined(role) && role >= required;
    }
}
