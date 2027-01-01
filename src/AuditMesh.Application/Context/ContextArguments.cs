using System.Text.RegularExpressions;
using Levante.AuditMesh.Application.Settings;

namespace Levante.AuditMesh.Application.Context;

/// <summary>
/// Values an operator can send to a server. What is possible depends on the kind of the server, and there is no placeholder for source
/// code, so it cannot leave the installation this way.
/// </summary>
public static partial class ContextArguments
{
    private static readonly string[] Link = ["contract", "type", "provider", "consumer"];

    /// <summary>What a server of this kind can get to know (ADR-037).</summary>
    public static IReadOnlyList<string> Allowed(ContextKind kind) => kind switch
    {
        ContextKind.Schemas => Link,
        ContextKind.Documentation => [.. Link, "repository", "profile"],
        // Only an index of the code needs to know which code is meant.
        ContextKind.Code => ["repository", "profile", "commit", "directory"],
        _ => [],
    };

    /// <summary>The names in braces, also unknown ones.</summary>
    public static IReadOnlySet<string> Find(IEnumerable<string> templates) =>
        templates.SelectMany(static template => Placeholder().Matches(template)).Select(static match => match.Groups[1].Value).ToHashSet(StringComparer.Ordinal);

    /// <summary>The question belongs to a link between two repositories. Otherwise it belongs to the files of one.</summary>
    public static bool IsAboutLink(ContextKind kind, ContextCapabilitySettings capability) =>
        kind == ContextKind.Schemas || Find(capability.Arguments.Values).Overlaps(Link);

    /// <returns>Null: the arguments are fine.</returns>
    public static string? FindProblem(ContextKind kind, ContextCapabilitySettings capability)
    {
        var used = Find(capability.Arguments.Values);
        var allowed = Allowed(kind);
        return capability.Arguments.Values.Any(static template => template.Length > 200) ? "An argument has up to 200 characters."
            : !used.All(allowed.Contains) ? $"Known placeholders: {string.Join(", ", allowed.Select(static name => $"{{{name}}}"))}."
            : used.Overlaps(Link) && !used.All(Link.Contains) ? "A question is either about a link or about the files of one repository."
            : null;
    }

    public static IReadOnlyDictionary<string, string> Fill(ContextCapabilitySettings capability, Func<string, string> value) =>
        capability.Arguments.ToDictionary(static item => item.Key, item => Placeholder().Replace(item.Value, match => value(match.Groups[1].Value)));

    [GeneratedRegex(@"\{([^{}]*)\}")]
    private static partial Regex Placeholder();
}
