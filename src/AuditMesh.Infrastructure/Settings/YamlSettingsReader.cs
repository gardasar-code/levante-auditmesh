using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Levante.AuditMesh.Application;
using Levante.AuditMesh.Application.Settings;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;
using YamlDotNet.RepresentationModel;

namespace Levante.AuditMesh.Infrastructure.Settings;

/// <summary>
/// Turns YAML into JSON and reads it with the same strict rules as every other contract. <c>${NAME}</c> is replaced from the
/// variables with the prefix <see cref="VariablePrefix"/> only, so a file cannot copy a credential of the process.
/// </summary>
public sealed partial class YamlSettingsReader(SettingsNormalizer normalizer, Func<string, string?> variables) : ISettingsReader
{
    public const string VariablePrefix = "AUDITMESH_VAR_";
    private const int MaxLength = 1024 * 1024;

    public SettingsResult Read(string text)
    {
        if (text.Length > MaxLength)
        {
            return Fail("file", "The file is larger than 1 MiB.");
        }

        YamlNode root;
        try
        {
            RefuseAliases(text);
            var stream = new YamlStream();
            stream.Load(new StringReader(text));
            if (stream.Documents is not [{ RootNode: YamlMappingNode mapping }])
            {
                return Fail("file", "One YAML document with keys is expected.");
            }

            root = mapping;
        }
        catch (YamlException exception)
        {
            return Fail("file", exception.Message, (int)exception.Start.Line);
        }

        var problems = new List<SettingsProblem>();
        var json = Convert(root, string.Empty, problems);
        if (problems.Count > 0)
        {
            return new SettingsResult([], problems);
        }

        try
        {
            var result = normalizer.Normalize(json.Deserialize<SettingsFile>(AuditMeshJson.Options)!);
            return result with { Problems = [.. result.Problems.Select(problem => problem with { Line = FindLine(root, problem.Path) })] };
        }
        catch (JsonException exception)
        {
            var path = (exception.Path ?? "$").TrimStart('$').TrimStart('.');
            var message = exception.Message.Split(" Path: ")[0];
            return Fail(path.Length == 0 ? "file" : path, message, FindLine(root, path));
        }
    }

    /// <summary>A few lines with aliases can describe gigabytes.</summary>
    private static void RefuseAliases(string text)
    {
        var parser = new Parser(new StringReader(text));
        while (parser.MoveNext())
        {
            if (parser.Current is AnchorAlias or NodeEvent { Anchor.IsEmpty: false })
            {
                throw new YamlException(parser.Current.Start, parser.Current.End, "Anchors and aliases are not supported.");
            }
        }
    }

    private JsonNode? Convert(YamlNode node, string path, List<SettingsProblem> problems)
    {
        switch (node)
        {
            case YamlMappingNode mapping:
                var result = new JsonObject();
                foreach (var (key, value) in mapping.Children)
                {
                    var name = (key as YamlScalarNode)?.Value ?? string.Empty;
                    result[name] = Convert(value, path.Length == 0 ? name : $"{path}.{name}", problems);
                }

                return result;
            case YamlSequenceNode sequence:
                return new JsonArray([.. sequence.Children.Select((item, index) =>
                    Convert(item, string.Create(CultureInfo.InvariantCulture, $"{path}[{index}]"), problems))]);
            case YamlScalarNode { Value: { } text } scalar:
                if (scalar.Style is ScalarStyle.Plain)
                {
                    switch (text)
                    {
                        case "" or "~" or "null":
                            return null;
                        case "true" or "false":
                            return text == "true";
                    }

                    if (long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number))
                    {
                        return number;
                    }
                }

                return Variable().Replace(text, match =>
                {
                    var name = match.Groups[1].Value;
                    var value = name.StartsWith(VariablePrefix, StringComparison.Ordinal) ? variables(name) : null;
                    if (value is null)
                    {
                        problems.Add(new(path, $"The variable {name} is not set or does not start with {VariablePrefix}.", (int)scalar.Start.Line));
                    }

                    return value ?? string.Empty;
                });
            default:
                return null;
        }
    }

    /// <summary>The line of the deepest part of the path that exists in the file.</summary>
    private static int? FindLine(YamlNode root, string path)
    {
        var node = root;
        long line = root.Start.Line;
        foreach (Match part in PathPart().Matches(path))
        {
            YamlNode? next = null;
            if (part.Groups["index"].Success && node is YamlSequenceNode sequence)
            {
                next = sequence.Children.ElementAtOrDefault(int.Parse(part.Groups["index"].ValueSpan, CultureInfo.InvariantCulture));
                line = next?.Start.Line ?? line;
            }
            else if (node is YamlMappingNode mapping)
            {
                var pair = mapping.Children.FirstOrDefault(item => (item.Key as YamlScalarNode)?.Value == part.Groups["name"].Value);
                next = pair.Value;
                line = pair.Key?.Start.Line ?? line;
            }

            if (next is null)
            {
                break;
            }

            node = next;
        }

        return (int)line;
    }

    private static SettingsResult Fail(string path, string message, int? line = null) => new([], [new(path, message, line)]);

    [GeneratedRegex(@"\$\{([A-Za-z0-9_]+)\}")]
    private static partial Regex Variable();

    // A name is everything between the dots. System.Text.Json writes one with a space or the like as ['max units'].
    [GeneratedRegex(@"\['(?<name>.*?)'\]|\[(?<index>\d+)\]|(?<name>[^.\[\]]+)")]
    private static partial Regex PathPart();
}
