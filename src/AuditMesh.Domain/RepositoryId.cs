using System.Diagnostics.CodeAnalysis;

namespace Levante.AuditMesh.Domain;

/// <summary>Id of a repository inside its workspace. It is chosen by the operator and does not depend on a path or a URL.</summary>
public readonly record struct RepositoryId : ITextValue<RepositoryId>
{
    private readonly string? _value;

    private RepositoryId(string value) => _value = value;

    public string Value => _value ?? throw new InvalidOperationException("The repository id is not set.");

    public static RepositoryId Parse(string value) =>
        TryParse(value, out var id) ? id : throw new FormatException($"A repository id must be {Slug.Rule}.");

    public static bool TryParse([NotNullWhen(true)] string? value, out RepositoryId id)
    {
        var valid = Slug.IsValid(value);
        id = valid ? new RepositoryId(value!) : default;
        return valid;
    }

    public override string ToString() => Value;
}
