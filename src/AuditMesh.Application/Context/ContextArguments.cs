using System.Text.RegularExpressions;
using Levante.AuditMesh.Domain.Graph;

namespace Levante.AuditMesh.Application.Context;

/// <summary>
/// Values an operator can send to a server. There is no placeholder for source code, paths or commits, so they cannot leave the
/// installation this way.
/// </summary>
public static partial class ContextArguments
{
    public static IReadOnlyList<string> Placeholders { get; } = ["contract", "type", "provider", "consumer"];

    public static bool IsValid(string template) =>
        template.Length <= 200 && Placeholder().Matches(template).All(static match => Placeholders.Contains(match.Groups[1].Value));

    public static string Fill(string template, GraphEdge edge) => Placeholder().Replace(template, match => match.Groups[1].Value switch
    {
        "contract" => edge.Contract,
        "type" => edge.Type.ToString().ToLowerInvariant(),
        "provider" => edge.Provider!.Value.Value,
        "consumer" => edge.Consumer!.Value.Value,
        _ => match.Value,
    });

    [GeneratedRegex(@"\{([^{}]*)\}")]
    private static partial Regex Placeholder();
}
