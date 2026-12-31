using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Levante.AuditMesh.Application.Contracts;
using Levante.AuditMesh.Domain.Graph;

namespace Levante.AuditMesh.Application.Graph;

/// <summary>A contract between running programs: a route, a service or a topic.</summary>
/// <param name="Type">Kind of it.</param>
/// <param name="Contract">Its name. In braces when only the expression in the source is known.</param>
/// <param name="Path">File.</param>
/// <param name="Line">Line in it.</param>
/// <param name="Described">Only a description. It can be a copy of what somebody else offers.</param>
public sealed record LinkFact(ContractType Type, string Contract, string Path, int Line, bool Described = false)
{
    /// <summary>The source shows an expression and not the name.</summary>
    public bool IsNamed => !Contract.StartsWith('{');
}

public sealed partial class ContractFacts
{
    private readonly ProtoReader _protos = new();
    private readonly TopicReader _topics = new();
    private readonly List<ContractSchema> _schemas = [];
    private readonly List<LinkFact> _described = [];
    private readonly List<(string Service, bool Offers, bool Certain, string Path, int Line)> _grpc = [];
    private List<ContractSchema>? _allSchemas;

    /// <summary>What programs of the repository offer to others.</summary>
    public IEnumerable<LinkFact> Offers() =>
    [
        .. Routes.Select(static item => new LinkFact(ContractType.Http, $"{item.Method} {item.Route}", item.Path, item.Line, item.Described)),
        .. Services(offers: true),
        .. AllSchemas().Where(static item => item.Type == ContractType.Grpc).Select(static item => new LinkFact(ContractType.Grpc, item.Contract, item.Path, item.Line, Described: true)),
        .. Topics(publishes: true),
        .. _described.Where(static item => item.Described),
    ];

    /// <summary>What they use.</summary>
    public IEnumerable<LinkFact> Uses() =>
    [
        .. Calls.Select(static item => new LinkFact(ContractType.Http, $"{item.Method} {item.Route}", item.Path, item.Line)),
        .. Services(offers: false),
        .. Topics(publishes: false),
        .. _described.Where(static item => !item.Described),
    ];

    /// <summary>Descriptions of a contract. More than one means that it is not clear which of them counts.</summary>
    public IReadOnlyList<ContractSchema> SchemasOf(ContractType type, string contract)
    {
        List<ContractSchema> found = [.. AllSchemas().Where(item => item.Type == type && item.Contract == contract)];
        // A registry keeps every version. The last one is in force.
        return found.Count > 1 && found.TrueForAll(static item => SubjectFile().IsMatch(item.Path)) && found.TrueForAll(static item => item.Version is not null)
            && found.MaxBy(static item => long.Parse(item.Version!, CultureInfo.InvariantCulture)) is { } last ? [last] : found;
    }

    /// <summary>A <c>.proto</c> file can use others, so they are put together when all are read.</summary>
    internal IReadOnlyList<ContractSchema> AllSchemas() => _allSchemas ??= [.. _schemas, .. _protos.Schemas()];

    /// <summary>Another class can have such a name too. It counts when the file speaks of gRPC or the repository declares the service.</summary>
    private IEnumerable<LinkFact> Services(bool offers) => _grpc.Where(item => item.Offers == offers)
        .Select(item => (Item: item, Name: FullName(item.Service)))
        .Where(item => item.Item.Certain || _protos.Services.Contains(item.Name))
        .Select(static item => new LinkFact(ContractType.Grpc, item.Name, item.Item.Path, item.Item.Line));

    private IEnumerable<LinkFact> Topics(bool publishes) => _topics.Read().Where(item => item.Publishes == publishes)
        .Select(static item => new LinkFact(ContractType.Kafka, item.Name ?? $"{{{item.Written}}}", item.Path, item.Line));

    /// <summary>Generated code has only the short name. The files of the repository know the rest.</summary>
    private string FullName(string service) =>
        _protos.Services.Where(name => name == service || name.EndsWith("." + service, StringComparison.Ordinal)).Take(2).ToList() is [var only] ? only : service;

    private void ReadGrpc(string path, string text)
    {
        foreach (var (pattern, offers) in ((Regex, bool)[])[(GrpcBase(), true), (GrpcClient(), false)])
        {
            foreach (Match match in pattern.Matches(text))
            {
                // The generator nests both classes into one with the name of the service.
                if (match.Groups[1].Value == match.Groups[2].Value)
                {
                    var fact = (match.Groups[1].Value, offers, text.Contains("Grpc", StringComparison.Ordinal), path, LineAt(text, match.Index));
                    if (!_grpc.Contains(fact))
                    {
                        _grpc.Add(fact);
                    }
                }
            }
        }
    }

    /// <returns>True when the document describes contracts.</returns>
    private bool ReadDescription(string path, string text, JsonElement root)
    {
        if (SubjectFile().Match(path) is { Success: true } subject)
        {
            var elements = new SchemaElements(new SchemaBudget());
            var isAvro = path.EndsWith(".avsc", StringComparison.OrdinalIgnoreCase);
            if (isAvro)
            {
                AvroReader.Read(elements, root, "value");
            }
            else
            {
                new JsonSchemaReader(root).Read(elements, root, "value", null, "value", SchemaRole.Output, true);
            }

            _schemas.Add(new ContractSchema
            {
                Type = ContractType.Kafka,
                Contract = subject.Groups[1].Value,
                Format = isAvro ? SchemaFormat.Avro : SchemaFormat.Json,
                Version = subject.Groups[2] is { Success: true } version ? version.Value : null,
                Path = path,
                Elements = elements,
            });
            return true;
        }

        if (OpenApiReader.Fits(root))
        {
            foreach (var schema in OpenApiReader.Read(root, path, route => LineOf(text, route)))
            {
                _schemas.Add(schema);
                var separator = schema.Contract.IndexOf(' ', StringComparison.Ordinal);
                Routes.Add(new RouteFact(schema.Contract[..separator], schema.Contract[(separator + 1)..], path, schema.Line, Described: true));
            }

            return true;
        }

        if (AsyncApiReader.Fits(root))
        {
            foreach (var (schema, sends, receives) in AsyncApiReader.Read(root, path, topic => LineOf(text, topic)))
            {
                var named = schema with { Contract = TopicReader.IsTopic(schema.Contract) ? schema.Contract : $"{{{schema.Contract}}}" };
                _schemas.Add(named);
                // A document that names no direction only describes the topic.
                if (sends || !receives)
                {
                    _described.Add(new LinkFact(ContractType.Kafka, named.Contract, path, schema.Line, Described: true));
                }

                if (receives)
                {
                    _described.Add(new LinkFact(ContractType.Kafka, named.Contract, path, schema.Line));
                }
            }

            return true;
        }

        return false;
    }

    /// <summary>The first line with the name as a key, in JSON or YAML.</summary>
    private static int LineOf(string text, string name)
    {
        foreach (var quoted in (string[])[$"\"{name}\"", $"'{name}'", $"{name}:", name])
        {
            if (text.IndexOf(quoted, StringComparison.Ordinal) is var index and >= 0)
            {
                return LineAt(text, index);
            }
        }

        return 1;
    }

    private static int LineAt(string text, int index) => text.AsSpan(0, index).Count('\n') + 1;

    /// <summary>The usual name of a subject in a schema registry, with or without its version.</summary>
    [GeneratedRegex(@"(?:\A|/)([a-zA-Z0-9._-]{1,249}?)-value(?:[._-]v([0-9]{1,9}))?\.(?:avsc|json)\z", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex SubjectFile();

    [GeneratedRegex(@":\s*(?:global::)?(?:\w+\.)*?(\w+)\.(\w+)Base\b", Safe)]
    private static partial Regex GrpcBase();

    [GeneratedRegex(@"\b(\w+)\.(\w+)Client\b", Safe)]
    private static partial Regex GrpcClient();
}
