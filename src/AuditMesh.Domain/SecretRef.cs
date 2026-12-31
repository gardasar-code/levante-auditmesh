using System.Diagnostics.CodeAnalysis;

namespace Levante.AuditMesh.Domain;

/// <summary>
/// A name of a credential, written as <c>secret:name</c>. Configuration, the database and reports hold only this name; the
/// value is resolved at the moment of use by the process that needs it.
/// </summary>
public readonly record struct SecretRef : ITextValue<SecretRef>
{
    private const string Prefix = "secret:";

    private readonly string? _name;

    private SecretRef(string name) => _name = name;

    public string Name => _name ?? throw new InvalidOperationException("The secret reference is not set.");

    /// <summary>The reference itself, not the credential.</summary>
    public string Value => Prefix + Name;

    /// <summary>The message does not repeat the text: it can be a credential pasted by mistake.</summary>
    public static SecretRef Parse(string value) =>
        TryParse(value, out var reference)
            ? reference
            : throw new FormatException("A credential must be a reference like 'secret:name', not a value.");

    public static bool TryParse([NotNullWhen(true)] string? value, out SecretRef reference)
    {
        if (value is not null && value.StartsWith(Prefix, StringComparison.Ordinal) && Slug.IsValid(value[Prefix.Length..]))
        {
            reference = new SecretRef(value[Prefix.Length..]);
            return true;
        }

        reference = default;
        return false;
    }

    public override string ToString() => Value;
}
