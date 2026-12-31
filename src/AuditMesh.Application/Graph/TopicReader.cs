using System.Text.RegularExpressions;

namespace Levante.AuditMesh.Application.Graph;

/// <param name="Name">The topic. Null when the source does not show it.</param>
/// <param name="Written">What stands in the source.</param>
/// <param name="Publishes">Otherwise it reads.</param>
/// <param name="Path">File.</param>
/// <param name="Line">Line in it.</param>
public sealed record TopicFact(string? Name, string Written, bool Publishes, string Path, int Line);

/// <summary>
/// Finds the topics that code publishes to and reads. A name counts when it is written as a text or as a constant with one value. Anything
/// else comes from a configuration and stays unknown.
/// </summary>
public sealed partial class TopicReader
{
    private readonly List<(string Written, bool Publishes, string Path, int Line)> _uses = [];
    private readonly Dictionary<string, List<(string Path, string Value)>> _constants = new(StringComparer.Ordinal);
    private readonly Dictionary<string, HashSet<string>> _types = new(StringComparer.Ordinal);

    public void ReadCSharp(string path, string text)
    {
        ReadConstants(CSharpConstant(), path, text);
        if (!text.Contains("Confluent.Kafka", StringComparison.Ordinal) && !text.Contains("IProducer<", StringComparison.Ordinal) && !text.Contains("IConsumer<", StringComparison.Ordinal))
        {
            return;
        }

        Add(CSharpProduce(), publishes: true, path, text);
        Add(CSharpSubscribe(), publishes: false, path, text);
    }

    public void ReadTypeScript(string path, string text)
    {
        ReadConstants(ScriptConstant(), path, text);
        Add(ScriptSend(), publishes: true, path, text);
        Add(ScriptSubscribe(), publishes: false, path, text);
    }

    /// <summary>Constants can stand in any file, so the names are known when all files are read.</summary>
    public IEnumerable<TopicFact> Read() => _uses.Select(item => new TopicFact(Resolve(item.Written, item.Path), Shorten(item.Written), item.Publishes, item.Path, item.Line)).Distinct();

    public static bool IsTopic(string text) => Topic().IsMatch(text);

    private void ReadConstants(Regex pattern, string path, string text)
    {
        foreach (Match match in pattern.Matches(text))
        {
            if (IsTopic(match.Groups[2].Value))
            {
                if (!_constants.TryGetValue(match.Groups[1].Value, out var values))
                {
                    _constants[match.Groups[1].Value] = values = [];
                }

                values.Add((path, match.Groups[2].Value));
                if (!_types.ContainsKey(path))
                {
                    _types[path] = [.. TypeName().Matches(text).Select(static item => item.Groups[1].Value)];
                }
            }
        }
    }

    private void Add(Regex pattern, bool publishes, string path, string text)
    {
        foreach (Match match in pattern.Matches(text))
        {
            var argument = match.Groups["topic"];
            // A subscription to events of the process gets a function.
            if (argument.Value.Contains("=>", StringComparison.Ordinal))
            {
                continue;
            }

            var line = text.AsSpan(0, match.Index).Count('\n') + 1;
            foreach (Match name in Name().Matches(argument.Value))
            {
                if (name.Value is not ("new" or "string" or "List" or "as" or "const"))
                {
                    _uses.Add((name.Value, publishes, path, line));
                }
            }
        }
    }

    private string? Resolve(string written, string path)
    {
        if (written[0] is '"' or '\'' or '`')
        {
            return written[1..^1] is var text && IsTopic(text) ? text : null;
        }

        var parts = written.Split('.');
        if (!_constants.TryGetValue(parts[^1], out var values))
        {
            return null;
        }

        // A name in the same file hides others. With a class in front of it the class has to be in the file.
        var near = parts.Length > 1 && parts[^2] is not "this"
            ? values.FindAll(item => _types[item.Path].Contains(parts[^2]))
            : values.Exists(item => item.Path == path) ? values.FindAll(item => item.Path == path) : values;
        return near.Select(static item => item.Value).Distinct().Take(2).ToList() is [var only] ? only : null;
    }

    private static string Shorten(string text) => text.Length > 100 ? text[..100] + "…" : text;

    private const RegexOptions Safe = RegexOptions.NonBacktracking | RegexOptions.CultureInvariant;

    [GeneratedRegex(@"\A[a-zA-Z0-9._-]{1,249}\z", Safe)]
    private static partial Regex Topic();

    [GeneratedRegex(@"\b(?:const|static\s+readonly)\s+string\s+(\w+)\s*=\s*""([^""\n]*)""", Safe)]
    private static partial Regex CSharpConstant();

    [GeneratedRegex(@"\bconst\s+(\w+)\s*(?::\s*string\s*)?=\s*['""]([^'""\n]*)['""]", Safe)]
    private static partial Regex ScriptConstant();

    [GeneratedRegex(@"\b(?:class|struct|record|interface)\s+(\w+)", Safe)]
    private static partial Regex TypeName();

    [GeneratedRegex(@"\.Produce(?:Async)?\s*\(\s*(?:new\s+TopicPartition\s*\(\s*)?(?<topic>\$?""[^""\n]*""|[A-Za-z_][\w.]*)\s*,", Safe)]
    private static partial Regex CSharpProduce();

    [GeneratedRegex(@"\.Subscribe\s*\(\s*(?<topic>[^()\n]{1,500})\)", Safe)]
    private static partial Regex CSharpSubscribe();

    [GeneratedRegex(@"\b\w*producer\w*\s*\.\s*send\s*\(\s*\{[^{}]{0,300}?\btopic\s*:\s*(?<topic>'[^'\n]*'|""[^""\n]*""|`[^`\n]*`|[A-Za-z_][\w.]*)", Safe | RegexOptions.IgnoreCase)]
    private static partial Regex ScriptSend();

    [GeneratedRegex(@"\b\w*consumer\w*\s*\.\s*subscribe\s*\(\s*\{[^{}]{0,300}?\btopics?\s*:\s*(?<topic>\[[^\]]{0,500}\]|'[^'\n]*'|""[^""\n]*""|`[^`\n]*`|[A-Za-z_][\w.]*)", Safe | RegexOptions.IgnoreCase)]
    private static partial Regex ScriptSubscribe();

    [GeneratedRegex(@"\$?""[^""\n]*""|'[^'\n]*'|`[^`\n]*`|[A-Za-z_][\w.]*", Safe)]
    private static partial Regex Name();
}
