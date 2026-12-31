using System.Diagnostics.CodeAnalysis;

namespace Levante.AuditMesh.Domain;

/// <summary>Id of a workspace: the border of isolation for everything AuditMesh stores.</summary>
public readonly record struct WorkspaceId : ITextValue<WorkspaceId>
{
    private readonly string? _value;

    private WorkspaceId(string value) => _value = value;

    public string Value => _value ?? throw new InvalidOperationException("The workspace id is not set.");

    public static WorkspaceId Parse(string value) =>
        TryParse(value, out var id) ? id : throw new FormatException($"A workspace id must be {Slug.Rule}.");

    public static bool TryParse([NotNullWhen(true)] string? value, out WorkspaceId id)
    {
        var valid = Slug.IsValid(value);
        id = valid ? new WorkspaceId(value!) : default;
        return valid;
    }

    public override string ToString() => Value;
}
