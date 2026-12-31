using System.Text.Json;
using Levante.AuditMesh.Domain.Graph;

namespace Levante.AuditMesh.Application.Contracts;

/// <param name="Schema">The contract. Its name is the topic.</param>
/// <param name="Sends">The application publishes to it.</param>
/// <param name="Receives">The application reads it.</param>
public sealed record DescribedTopic(ContractSchema Schema, bool Sends, bool Receives);

/// <summary>Reads AsyncAPI 2 and 3 documents.</summary>
public static class AsyncApiReader
{
    public static bool Fits(JsonElement root) => JsonText.Of(root, "asyncapi") is { } version && (version.StartsWith("2.", StringComparison.Ordinal) || version.StartsWith("3.", StringComparison.Ordinal));

    public static IEnumerable<DescribedTopic> Read(JsonElement root, string path, Func<string, int> line)
    {
        var schemas = new JsonSchemaReader(root);
        var budget = new SchemaBudget();
        var isOld = JsonText.Of(root, "asyncapi")!.StartsWith('2');
        var version = JsonText.Get(root, "info") is { } info ? JsonText.Of(info, "version") : null;
        var directions = isOld ? null : Directions(root);
        foreach (var channel in JsonText.Object(root, "channels"))
        {
            if (schemas.Resolve(channel.Value) is not { } item)
            {
                continue;
            }

            var topic = isOld ? channel.Name : JsonText.Of(item, "address") ?? channel.Name;
            var elements = new SchemaElements(budget);
            // In version 2 the words belong to the other side: others can subscribe to what the application sends.
            var sends = isOld ? JsonText.Get(item, "subscribe") is not null : directions!.Contains((channel.Name, "send"));
            var receives = isOld ? JsonText.Get(item, "publish") is not null : directions!.Contains((channel.Name, "receive"));
            foreach (var (name, message) in isOld ? OldMessages(schemas, item) : JsonText.Object(item, "messages").Select(static member => (member.Name, member.Value)))
            {
                ReadMessage(elements, schemas, name, message);
            }

            yield return new DescribedTopic(
                new ContractSchema
                {
                    Type = ContractType.Kafka,
                    Contract = topic,
                    Format = SchemaFormat.Json,
                    Version = version,
                    Path = path,
                    Line = line(isOld ? channel.Name : topic),
                    Elements = elements,
                },
                sends,
                receives);
        }
    }

    private static HashSet<(string Channel, string Action)> Directions(JsonElement root)
    {
        HashSet<(string, string)> found = [];
        foreach (var operation in JsonText.Object(root, "operations"))
        {
            if (JsonText.Of(operation.Value, "action") is { } action && JsonText.Get(operation.Value, "channel") is { } channel && JsonText.Of(channel, "$ref") is { } reference)
            {
                found.Add((Uri.UnescapeDataString(reference[(reference.LastIndexOf('/') + 1)..]).Replace("~1", "/", StringComparison.Ordinal), action));
            }
        }

        return found;
    }

    private static IEnumerable<(string Name, JsonElement Message)> OldMessages(JsonSchemaReader schemas, JsonElement channel)
    {
        foreach (var word in (string[])["subscribe", "publish"])
        {
            if (JsonText.Get(channel, word) is { } operation && JsonText.Get(operation, "message") is { } message)
            {
                List<JsonElement> all = [.. JsonText.Array(message, "oneOf")];
                foreach (var item in all.Count > 0 ? all : [message])
                {
                    var name = JsonText.Of(item, "$ref") is { } reference ? reference[(reference.LastIndexOf('/') + 1)..] : "message";
                    yield return (schemas.Resolve(item) is { } resolved ? JsonText.Of(resolved, "messageId") ?? name : name, item);
                }
            }
        }
    }

    private static void ReadMessage(SchemaElements elements, JsonSchemaReader schemas, string name, JsonElement reference)
    {
        if (schemas.Resolve(reference) is not { } message)
        {
            elements.Skip($"{name}: The message is described outside of the file.", outside: true);
            return;
        }

        name = JsonText.Of(message, "name") ?? name;
        if (!elements.Add(new SchemaElement { Key = name, Name = name, Role = SchemaRole.Output, Type = "message", Required = true }))
        {
            return;
        }

        if (JsonText.Get(message, "headers") is { } headers)
        {
            schemas.Read(elements, headers, name + " headers", name, name + " headers", SchemaRole.Output, true);
        }

        if (JsonText.Get(message, "payload") is not { } payload)
        {
            elements.Skip($"{name}: The message has no schema.");
            return;
        }

        // Version 3 names the language of the schema next to it, version 2 next to the payload.
        var format = JsonText.Of(payload, "schemaFormat") ?? JsonText.Of(message, "schemaFormat");
        var schema = JsonText.Of(payload, "schemaFormat") is null ? payload : JsonText.Get(payload, "schema");
        if (schema is null || (format is not null && !format.Contains("asyncapi", StringComparison.Ordinal) && !format.Contains("schema+", StringComparison.Ordinal)))
        {
            elements.Skip($"{name}: The language of the schema is not supported: {format}.");
            return;
        }

        schemas.Read(elements, schema.Value, name + " payload", name, name + " payload", SchemaRole.Output, true);
    }
}
