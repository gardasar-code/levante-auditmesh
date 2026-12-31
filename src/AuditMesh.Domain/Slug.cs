using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;

namespace Levante.AuditMesh.Domain;

/// <summary>The shared form of ids chosen by an operator: safe in a URL, a file name, a log and a metric.</summary>
internal static partial class Slug
{
    public const string Rule = "1 to 64 lowercase letters, digits and hyphens, without a hyphen at the ends";

    public static bool IsValid([NotNullWhen(true)] string? value) => value is not null && Pattern().IsMatch(value);

    [GeneratedRegex(@"\A[a-z0-9]([a-z0-9-]{0,62}[a-z0-9])?\z")]
    private static partial Regex Pattern();
}
