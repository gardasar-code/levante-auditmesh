using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Levante.AuditMesh.Application.Reports;
using Levante.AuditMesh.Domain;

namespace Levante.AuditMesh.Application.Alerts;

/// <param name="Tool">Name of the driver. Null: it has none.</param>
/// <param name="Version">As the tool writes it.</param>
/// <param name="Problem">Why nothing of it can be used.</param>
/// <param name="Alerts">Without repetitions.</param>
public sealed record SarifRun(string? Tool, string? Version, string? Problem, IReadOnlyList<Alert> Alerts)
{
    public int Total { get; init; }

    public int Duplicates { get; init; }

    public int Ignored { get; init; }

    public int Unusable { get; init; }
}

/// <summary>
/// Reads SARIF 2.1.0. The file comes from outside, so nothing in it is followed: no address is opened, and a path outside of the
/// repository is no path. Snippets, flows and fixes are left out.
/// </summary>
public static partial class SarifReader
{
    public const int MaxRuns = 20;
    public const int MaxResults = 20_000;

    private const int MaxName = 100;
    private const int MaxMessage = 500;
    private const int MaxPath = 1000;

    /// <param name="content">The file.</param>
    /// <param name="commit">The commit the caller names. A file that names another one is refused.</param>
    /// <param name="root">Directory of the checkout, for tools that write absolute paths.</param>
    /// <returns>One item for each tool, or the reason why the file cannot be read.</returns>
    public static (IReadOnlyList<SarifRun> Runs, string? Problem) Read(ReadOnlyMemory<byte> content, CommitSha commit, string? root)
    {
        try
        {
            using var json = JsonDocument.Parse(content.Span.StartsWith("\uFEFF"u8) ? content[3..] : content);
            if (Text(json.RootElement, "version") != "2.1.0")
            {
                return ([], "Only SARIF 2.1.0 is supported.");
            }

            var runs = Items(json.RootElement, "runs");
            return runs.Count is 0 or > MaxRuns
                ? ([], $"The file needs 1 to {MaxRuns} runs.")
                : ([.. runs.Select(run => ReadRun(run, commit, root is null ? null : Normalize(root).TrimEnd('/') + "/")).GroupBy(static run => run.Tool).Select(static group => group.Aggregate(Join))], null);
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            // The second one: a text with half of a character.
            return ([], "The file is not valid JSON.");
        }
    }

    private static SarifRun ReadRun(JsonElement run, CommitSha commit, string? root)
    {
        var driver = Get(Get(run, "tool"), "driver");
        var tool = Name(Text(driver, "name"));
        var version = Name(Text(driver, "semanticVersion") ?? Text(driver, "version"));
        var results = Items(run, "results");
        var problem = tool is null ? "The tool has no name."
            : Items(run, "versionControlProvenance").Select(static item => Text(item, "revisionId")).OfType<string>().Any(revision => !IsSame(commit, revision)) ? "The file is about another commit."
            : Items(run, "invocations").Any(static item => Get(item, "executionSuccessful") is { ValueKind: JsonValueKind.False }) ? "The tool says that it has failed."
            : results.Count > MaxResults ? $"The file has more than {MaxResults} results. Let the tool report less."
            : null;
        if (problem is not null)
        {
            return new SarifRun(tool, version, problem, []) { Total = results.Count };
        }

        var lists = new Lists(run, driver);
        Dictionary<(string, string, string, int, int), Alert> alerts = [];
        var (duplicates, ignored, unusable) = (0, 0, 0);
        foreach (var result in results)
        {
            if (IsIgnored(result))
            {
                ignored++;
            }
            else if (ReadAlert(run, lists, result, tool!, root) is not { } alert)
            {
                unusable++;
            }
            else if (!alerts.TryAdd(alert.Identity, alert))
            {
                duplicates++;
            }
        }

        return new SarifRun(tool, version, null, [.. alerts.Values]) { Total = results.Count, Duplicates = duplicates, Ignored = ignored, Unusable = unusable };
    }

    /// <summary>A tool can have a run for each language. Half of its answer would look like all of it.</summary>
    private static SarifRun Join(SarifRun first, SarifRun second)
    {
        var total = first.Total + second.Total;
        if ((first.Problem ?? second.Problem) is { } problem)
        {
            return new SarifRun(first.Tool, first.Version ?? second.Version, problem, []) { Total = total };
        }

        List<Alert> alerts = [.. first.Alerts.Concat(second.Alerts).DistinctBy(static item => item.Identity)];
        return new SarifRun(first.Tool, first.Version ?? second.Version, null, alerts)
        {
            Total = total,
            Duplicates = first.Duplicates + second.Duplicates + first.Alerts.Count + second.Alerts.Count - alerts.Count,
            Ignored = first.Ignored + second.Ignored,
            Unusable = first.Unusable + second.Unusable,
        };
    }

    private static bool IsSame(CommitSha commit, string revision) => revision.Length >= 7 && commit.Value.StartsWith(revision, StringComparison.OrdinalIgnoreCase);

    private static bool IsIgnored(JsonElement result)
    {
        var suppressions = Items(result, "suppressions");
        return Text(result, "kind") is not (null or "fail")
            || Text(result, "level") == "none"
            || Text(result, "baselineState") == "absent"
            || (suppressions.Count > 0 && suppressions.TrueForAll(static item => Text(item, "status") is null or "accepted"));
    }

    private static Alert? ReadAlert(JsonElement run, Lists lists, JsonElement result, string tool, string? root)
    {
        var (id, rule) = lists.FindRule(result);
        var place = Get(Items(result, "locations").FirstOrDefault(), "physicalLocation");
        var region = Get(place, "region");
        var message = Shorten(PlainText.Clean(ReadMessage(Get(result, "message"), rule)), MaxMessage);
        if (Name(id) is not { } name || message.Length == 0 || Number(region, "startLine") is not (> 0 and var start) || ReadPath(run, lists, Get(place, "artifactLocation"), root) is not { } path)
        {
            return null;
        }

        return new Alert
        {
            Tool = tool,
            Rule = name,
            Level = (Text(result, "level") ?? Text(Get(rule, "defaultConfiguration"), "level")) switch
            {
                "error" => AlertLevel.Error,
                "note" => AlertLevel.Note,
                _ => AlertLevel.Warning,
            },
            Path = path,
            StartLine = start,
            EndLine = Math.Max(start, Number(region, "endLine") ?? start),
            Message = message,
        };
    }

    private static string ReadMessage(JsonElement message, JsonElement rule)
    {
        var text = Text(message, "text")
            ?? (Text(message, "id") is { } id ? Text(Get(Get(rule, "messageStrings"), id), "text") : null)
            ?? Text(Get(rule, "shortDescription"), "text")
            ?? string.Empty;
        var arguments = Items(message, "arguments").Select(static item => item.ValueKind == JsonValueKind.String ? item.GetString()! : string.Empty).ToList();
        return Placeholder().Replace(
            Shorten(text, 4 * MaxMessage),
            match => int.Parse(match.Groups[1].ValueSpan, CultureInfo.InvariantCulture) is var index && index < arguments.Count ? Shorten(arguments[index], MaxMessage) : match.Value);
    }

    private static string? ReadPath(JsonElement run, Lists lists, JsonElement location, string? root)
    {
        if (Text(location, "uri") is null && Number(location, "index") is { } index)
        {
            location = Get(lists.Artifacts.ElementAtOrDefault(index), "location");
        }

        if (Text(location, "uri") is not { Length: > 0 and <= MaxPath } uri)
        {
            return null;
        }

        var path = Normalize(uri);
        if (IsAbsolute(uri))
        {
            if (root is null || !path.StartsWith(root, StringComparison.Ordinal))
            {
                return null;
            }

            path = path[root.Length..];
        }
        else if (Text(location, "uriBaseId") is { } name && Text(Get(Get(run, "originalUriBaseIds"), name), "uri") is { Length: > 0 and <= MaxPath } address && !IsAbsolute(address))
        {
            // An absolute base is the checkout on some machine. A relative one is a directory of the repository.
            path = $"{Normalize(address).TrimEnd('/')}/{path}";
        }

        var parts = path.Split('/').Where(static part => part != ".").ToList();
        return parts.TrueForAll(static part => part is not ("" or "..") && !part.Any(char.IsControl)) ? string.Join('/', parts) : null;
    }

    /// <summary>Addresses, paths of Unix and paths of Windows get the same form.</summary>
    private static string Normalize(string address)
    {
        var path = address.StartsWith("file://", StringComparison.OrdinalIgnoreCase) ? address[7..] : address;
        path = Uri.UnescapeDataString(path).Replace('\\', '/');
        return Drive().IsMatch(path) ? "/" + path : path;
    }

    private static bool IsAbsolute(string address) => address[0] is '/' or '\\' || Scheme().IsMatch(address);

    private static string? Name(string? text) => text is null || PlainText.Clean(text) is not { Length: > 0 and <= MaxName } name ? null : name;

    private static string Shorten(string text, int max) => text.Length <= max ? text : text[..(char.IsHighSurrogate(text[max - 1]) ? max - 1 : max)];

    private static JsonElement Get(JsonElement element, string name) => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) ? value : default;

    private static string? Text(JsonElement element, string name) => Get(element, name) is { ValueKind: JsonValueKind.String } value ? value.GetString() : null;

    private static int? Number(JsonElement element, string name) => Get(element, name) is { ValueKind: JsonValueKind.Number } value && value.TryGetInt32(out var number) ? number : null;

    private static List<JsonElement> Items(JsonElement element, string name) => Get(element, name) is { ValueKind: JsonValueKind.Array } value ? [.. value.EnumerateArray()] : [];

    [GeneratedRegex(@"\{([0-9]{1,2})\}")]
    private static partial Regex Placeholder();

    [GeneratedRegex(@"\A[a-zA-Z][a-zA-Z0-9+.\-]*:")]
    private static partial Regex Scheme();

    [GeneratedRegex(@"\A[a-zA-Z]:/")]
    private static partial Regex Drive();

    /// <summary>What results refer to by number. An element of a document is found by counting, so the lists are read once.</summary>
    private sealed class Lists
    {
        private readonly List<JsonElement> _rules;
        private readonly List<List<JsonElement>> _extensions;
        private readonly Dictionary<string, JsonElement> _byId = new(StringComparer.Ordinal);

        public Lists(JsonElement run, JsonElement driver)
        {
            _rules = Items(driver, "rules");
            _extensions = [.. Items(Get(run, "tool"), "extensions").Select(static item => Items(item, "rules"))];
            Artifacts = Items(run, "artifacts");
            foreach (var rule in _rules)
            {
                if (Text(rule, "id") is { } id)
                {
                    _byId.TryAdd(id, rule);
                }
            }
        }

        public List<JsonElement> Artifacts { get; }

        /// <summary>A result names its rule by an id, by a number or both. The rules can be in an extension of the tool.</summary>
        public (string? Id, JsonElement Rule) FindRule(JsonElement result)
        {
            var reference = Get(result, "rule");
            var id = Text(result, "ruleId") ?? Text(reference, "id");
            var rules = Number(Get(reference, "toolComponent"), "index") is { } extension ? _extensions.ElementAtOrDefault(extension) ?? [] : _rules;
            var rule = (Number(result, "ruleIndex") ?? Number(reference, "index")) is { } index ? rules.ElementAtOrDefault(index) : id is null ? default : _byId.GetValueOrDefault(id);
            return (id ?? Text(rule, "id"), rule);
        }
    }
}
