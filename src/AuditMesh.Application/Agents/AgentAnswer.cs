using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Schema;
using System.Text.Json.Serialization;

namespace Levante.AuditMesh.Application.Agents;

/// <summary>An answer that does not follow the contract. The message names the place and never repeats the value.</summary>
public sealed class MalformedAnswerException(string message) : Exception(message);

/// <summary>Reads answers of agents. Stricter than the API: nothing unknown, repeated or missing is tolerated.</summary>
public static class AgentAnswer
{
    public const int MaxBytes = 1024 * 1024;
    private const int MaxTitle = 200;
    private const int MaxText = 4000;
    private const int MaxItems = 20;
    private const int MaxCandidates = 50;
    private const int MaxAnchorLines = 200;

    /// <summary>
    /// What <see cref="ParseCandidates"/> demands and the schema cannot say. The agent is told all of it: a requirement it does not know costs
    /// the whole answer. A change here needs a new version of the profiles.
    /// </summary>
    internal static IReadOnlyList<string> CandidateRequirements { get; } =
    [
        "`counterEvidence` of every candidate has at least one entry: an objection you looked for, and why it does not hold.",
        $"`evidence` of every candidate has 1 to {MaxItems} places that exist in the documents, each with at most {MaxAnchorLines} lines.",
        "At least one place of every candidate has a `symbol`: the plain name of the declaration these lines belong to, for example the method, without parameters. For C# statements outside of any declaration it is `<top level>`. Where you are not sure, `symbol` is null.",
        $"`title` has at most {MaxTitle} characters.",
        $"`assumptions`, `counterEvidence` and `openQuestions` have at most {MaxItems} entries, `candidates` at most {MaxCandidates}.",
    ];

    /// <summary>Not demanded: an answer is not worse because its notes are missing.</summary>
    internal static IReadOnlyList<string> OrderOfWork { get; } =
    [
        "Fill `considered` first. Go through every file with the role `subject` and name the places that deserve a closer look for this task, at most 20 in all: the place, what could go wrong there, and what you found when you followed the code.",
        "Decide about `candidates` only after that. A suspicion that did not hold stays in `considered` and is not repeated elsewhere.",
    ];

    private static readonly JsonSerializerOptions Options = new(AuditMeshJson.Options)
    {
        AllowDuplicateProperties = false,
        RespectNullableAnnotations = true,
        MaxDepth = 16,
        NumberHandling = JsonNumberHandling.Strict,
        PropertyNameCaseInsensitive = false,
    };

    /// <summary>Not for the schema: a converter of our own hides from the exporter which texts can be null.</summary>
    private static readonly JsonSerializerOptions AnswerOptions = new(Options) { Converters = { new PlainTextConverter() } };

    /// <summary>
    /// For the agent. It holds the structure; lengths and references are checked here after the answer. Providers that enforce a schema
    /// accept only a part of the language: every property is required, every value has a type, and there are no references.
    /// </summary>
    public static string Schema<T>()
    {
        var schema = Options.GetJsonSchemaAsNode(typeof(T), new JsonSchemaExporterOptions
        {
            TreatNullObliviousAsNonNullable = true,
            TransformSchemaNode = static (_, node) =>
            {
                // Identifiers have their own converters, for which the exporter knows no type.
                if (node is not JsonObject item)
                {
                    return new JsonObject { ["type"] = "string" };
                }

                if (item["properties"] is JsonObject properties)
                {
                    item["required"] = new JsonArray([.. properties.Select(static property => JsonValue.Create(property.Key))]);
                    item["additionalProperties"] = false;
                }
                else if (item.ContainsKey("enum"))
                {
                    item["type"] = "string";
                }

                return item;
            },
        });
        Inline(schema, schema);
        return schema.ToJsonString(new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
    }

    public static T Parse<T>(string json)
    {
        if (System.Text.Encoding.UTF8.GetByteCount(json) > MaxBytes)
        {
            throw new MalformedAnswerException($"The answer is larger than {MaxBytes} bytes.");
        }

        try
        {
            return JsonSerializer.Deserialize<T>(json, AnswerOptions) ?? throw new MalformedAnswerException("The answer is empty.");
        }
        catch (JsonException exception)
        {
            throw new MalformedAnswerException($"The answer does not follow the schema at line {exception.LineNumber + 1}, position {exception.BytePositionInLine}.");
        }
    }

    public static CandidateBatch ParseCandidates(string json, string profile)
    {
        var batch = Parse<CandidateBatch>(json);
        Require(batch.SchemaVersion == CandidateBatch.CurrentVersion, "schemaVersion");
        Require(batch.Candidates.Count <= MaxCandidates, "candidates");
        Texts(batch.OpenQuestions, "openQuestions", MaxItems);
        Require(batch.NotInspected.Count <= 1000, "notInspected");
        foreach (var (candidate, index) in batch.Candidates.Select(static (item, index) => (item, index)))
        {
            var path = $"candidates[{index}]";
            Require(RuleCatalog.For(profile).Contains(candidate.Rule), $"{path}.rule");
            Text(candidate.Title, $"{path}.title", MaxTitle);
            Text(candidate.RootCause, $"{path}.rootCause");
            Text(candidate.Expected, $"{path}.expected");
            Text(candidate.Observed, $"{path}.observed");
            Text(candidate.Trigger, $"{path}.trigger");
            Text(candidate.Impact, $"{path}.impact");
            Texts(candidate.Assumptions, $"{path}.assumptions", MaxItems);
            Require(candidate.CounterEvidence.Count > 0, $"{path}.counterEvidence");
            Texts(candidate.CounterEvidence, $"{path}.counterEvidence", MaxItems);
            Claims(candidate.Evidence, $"{path}.evidence");
            Require(candidate.Evidence.Any(static item => item.Symbol is not null), $"{path}.evidence: at least one symbol");
        }

        return batch;
    }

    /// <summary>The exporter writes a repeated type as a path to the first one.</summary>
    private static void Inline(JsonNode? node, JsonNode root)
    {
        if (node is JsonArray items)
        {
            foreach (var item in items)
            {
                Inline(item, root);
            }
        }

        foreach (var (name, value) in node is JsonObject properties ? [.. properties] : (KeyValuePair<string, JsonNode?>[])[])
        {
            if (value is JsonObject && value["$ref"]?.GetValue<string>() is { } reference)
            {
                node![name] = reference.Split('/').Skip(1).Aggregate(root, static (current, part) => current[part]!).DeepClone();
            }

            Inline(node![name], root);
        }
    }

    internal static void Claims(IReadOnlyList<EvidenceClaim> claims, string path)
    {
        Require(claims.Count is > 0 and <= MaxItems, path);
        foreach (var claim in claims)
        {
            Require(claim.StartLine > 0 && claim.EndLine >= claim.StartLine && claim.EndLine - claim.StartLine < MaxAnchorLines, $"{path}: lines");
            Text(claim.Path, $"{path}: path", 1000);
            Require(claim.Symbol is null or { Length: > 0 and <= 300 }, $"{path}: symbol");
        }
    }

    internal static void Texts(IReadOnlyList<string> values, string path, int count)
    {
        Require(values.Count <= count, path);
        foreach (var value in values)
        {
            Text(value, path);
        }
    }

    internal static void Text(string value, string path, int length = MaxText) => Require(!string.IsNullOrWhiteSpace(value) && value.Length <= length, path);

    internal static void Require(bool condition, string path)
    {
        if (!condition)
        {
            throw new MalformedAnswerException($"The answer is not acceptable at {path}.");
        }
    }

    /// <summary>
    /// Models sometimes put control characters between the words. PostgreSQL cannot store U+0000, and nobody can read the others. The rest of
    /// the answer is as good as without them.
    /// </summary>
    private sealed class PlainTextConverter : JsonConverter<string>
    {
        public override string? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            var text = reader.TokenType == JsonTokenType.String ? reader.GetString()! : throw new JsonException();
            return text.Any(IsNoise) ? string.Concat(text.Where(static symbol => !IsNoise(symbol))) : text;
        }

        public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) => writer.WriteStringValue(value);

        private static bool IsNoise(char symbol) => symbol is < ' ' and not ('\t' or '\n' or '\r' or '\f') or '\u007f';
    }
}
