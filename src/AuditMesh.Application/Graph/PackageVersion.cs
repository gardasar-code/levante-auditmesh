using System.Globalization;
using System.Text.RegularExpressions;
using Levante.AuditMesh.Domain.Graph;

namespace Levante.AuditMesh.Application.Graph;

/// <summary>Semantic version, as far as two packages have to be compared.</summary>
public readonly partial record struct PackageVersion(int Major, int Minor, int Patch, string Suffix)
{
    public static PackageVersion? Parse(string? text)
    {
        if (text is null || Pattern().Match(text) is not { Success: true } match)
        {
            return null;
        }

        return int.TryParse(match.Groups[1].Value, CultureInfo.InvariantCulture, out var major)
            && int.TryParse(match.Groups[2].Value, CultureInfo.InvariantCulture, out var minor)
            && int.TryParse(match.Groups[3].Success ? match.Groups[3].Value : "0", CultureInfo.InvariantCulture, out var patch)
            ? new PackageVersion(major, minor, patch, match.Groups[4].Value)
            : null;
    }

    /// <summary>
    /// The version NuGet chooses for a range is the lowest one that fits. A floating version is chosen at restore, so it is not known here.
    /// </summary>
    public static PackageVersion? LowestOf(string? range) => range is null || range.Contains('*', StringComparison.Ordinal) || range.StartsWith('(')
        ? null
        : Parse(range.TrimStart('[').Split(',')[0].TrimEnd(']').Trim());

    public static VersionState Compare(PackageVersion? consumer, PackageVersion? provider) => (consumer, provider) switch
    {
        ({ } used, { } current) => used.CompareTo(current) switch { 0 => VersionState.Same, < 0 => VersionState.ConsumerOlder, _ => VersionState.ConsumerNewer },
        _ => VersionState.Unknown,
    };

    public int CompareTo(PackageVersion other)
    {
        var numbers = (Major, Minor, Patch).CompareTo((other.Major, other.Minor, other.Patch));
        // A version without a suffix is newer than its previews.
        return numbers != 0 ? numbers
            : Suffix.Length == 0 || other.Suffix.Length == 0 ? other.Suffix.Length.CompareTo(Suffix.Length)
            : string.CompareOrdinal(Suffix, other.Suffix);
    }

    [GeneratedRegex(@"\A(\d{1,9})\.(\d{1,9})(?:\.(\d{1,9}))?(?:\.0)?(?:-([0-9A-Za-z.-]+))?(?:\+.*)?\z")]
    private static partial Regex Pattern();
}
