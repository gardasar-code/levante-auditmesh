using Levante.AuditMesh.Application.Settings;

namespace Levante.AuditMesh.Application.Repairs;

/// <summary>Where a patch goes: the server, the project and the branch its request asks to change. The approval is for all three.</summary>
internal static class PatchDestination
{
    public static string Of(IPatchPublisher publisher, RepairPublishSettings target, string baseBranch) => $"{publisher.Describe(target)}#{baseBranch}";

    /// <summary>The branch that was named, also after the settings have another one. No project has the sign in its name.</summary>
    /// <returns>Null: it is another project.</returns>
    public static string? FindBranch(string? destination, IPatchPublisher publisher, RepairPublishSettings target)
    {
        var project = $"{publisher.Describe(target)}#";
        return destination?.StartsWith(project, StringComparison.Ordinal) == true ? destination[project.Length..] : null;
    }
}
