using System.Text.Json;

namespace Levante.AuditMesh.Application.Contracts;

/// <summary>Reads an Avro schema. Its fields are matched by name, and a reader fills a missing one with its own default.</summary>
public static class AvroReader
{
    /// <summary>Full name of the record. Null when the file holds something else.</summary>
    public static string? NameOf(JsonElement root) => JsonText.Of(root, "type") == "record" && JsonText.Of(root, "name") is { } name ? FullName(name, JsonText.Of(root, "namespace")) : null;

    public static void Read(SchemaElements elements, JsonElement schema, string key) => Read(elements, new Names(), schema, key, null, key, null, false, []);

    private static void Read(
        SchemaElements elements, Names names, JsonElement schema, string key, string? parent, string name, string? space, bool hasDefault, List<string> open)
    {
        var nullable = false;
        List<JsonElement> choices = [schema];
        if (schema.ValueKind == JsonValueKind.Array)
        {
            choices = [.. schema.EnumerateArray()];
            nullable = choices.RemoveAll(static item => item.ValueKind == JsonValueKind.String && item.GetString() == "null") > 0;
        }

        if (choices.Count != 1)
        {
            List<(string Name, JsonElement Schema)> named = [.. choices.Select(item => (Label(item, space), item))];
            if (elements.Add(Element("one of " + string.Join(", ", named.Select(static item => item.Name).Order(StringComparer.Ordinal)))))
            {
                foreach (var (label, choice) in named)
                {
                    Read(elements, names, choice, $"{key}<{label}>", key, $"{name}<{label}>", space, false, open);
                }
            }

            return;
        }

        var (type, body, inside) = names.Resolve(choices[0], space);
        if (open.Contains(type) || open.Count > SchemaElements.MaxDepth)
        {
            elements.Add(Element("recursive"));
            return;
        }

        var kind = body is { } known ? JsonText.Of(known, "type") ?? type : type;
        switch (kind)
        {
            case "record" or "error" when body is { } record:
                if (elements.Add(Element("record")))
                {
                    open.Add(type);
                    foreach (var field in JsonText.Array(record, "fields"))
                    {
                        if (JsonText.Of(field, "name") is { } own && JsonText.Get(field, "type") is { } value)
                        {
                            Read(elements, names, value, $"{key}.{own}", key, $"{name}.{own}", inside, JsonText.Get(field, "default") is not null, open);
                        }
                    }

                    open.RemoveAt(open.Count - 1);
                }

                break;
            case "enum" when body is { } values:
                elements.Add(Element("enum") with
                {
                    Values = [.. JsonText.Array(values, "symbols").Where(static item => item.ValueKind == JsonValueKind.String).Select(static item => item.GetString()!)],
                    AcceptsNewValues = JsonText.Get(values, "default") is not null,
                });
                break;
            case "array" or "map" when body is { } list:
                if (elements.Add(Element(kind)) && JsonText.Get(list, kind == "array" ? "items" : "values") is { } item)
                {
                    var mark = kind == "array" ? "[]" : "{}";
                    Read(elements, names, item, key + mark, key, name + mark, inside, false, open);
                }

                break;
            case "fixed" when body is { } bytes:
                elements.Add(Element("fixed") with { Limits = $"{type} {JsonText.Get(bytes, "size")}" });
                break;
            case "null" or "boolean" or "int" or "long" or "float" or "double" or "bytes" or "string":
                elements.Add(Element(body is { } logical && JsonText.Of(logical, "logicalType") is { } format ? $"{kind}/{format}" : kind) with
                {
                    Limits = body is { } number && JsonText.Get(number, "precision") is { } precision ? $"precision {precision}, scale {JsonText.Get(number, "scale")}" : null,
                });
                break;
            default:
                elements.Skip($"{name}: The type {type} is not described in the file.");
                elements.Add(Element(type));
                break;
        }

        // Every field is always written, so a reader without a default cannot do without it.
        SchemaElement Element(string text) => new()
        {
            Key = key,
            Parent = parent,
            Name = name,
            Role = SchemaRole.Output,
            Type = text,
            Required = true,
            Nullable = nullable,
            HasDefault = hasDefault,
        };
    }

    private static string Label(JsonElement schema, string? space) => schema.ValueKind == JsonValueKind.String ? schema.GetString()!
        : JsonText.Of(schema, "name") is { } name ? FullName(name, JsonText.Of(schema, "namespace") ?? space) : JsonText.Of(schema, "type") ?? "choice";

    private static string FullName(string name, string? space) => name.Contains('.', StringComparison.Ordinal) || string.IsNullOrEmpty(space) ? name : $"{space}.{name}";

    /// <summary>A named type is written out once and later only called by its name.</summary>
    private sealed class Names
    {
        private readonly Dictionary<string, (JsonElement Body, string? Space)> _known = new(StringComparer.Ordinal);

        /// <returns>Name of the type, its description and the namespace that is valid inside of it.</returns>
        public (string Type, JsonElement? Body, string? Space) Resolve(JsonElement schema, string? space)
        {
            if (schema.ValueKind == JsonValueKind.String)
            {
                var name = schema.GetString()!;
                return _known.TryGetValue(FullName(name, space), out var known) || _known.TryGetValue(name, out known) ? (FullName(name, space), known.Body, known.Space) : (name, null, space);
            }

            if (schema.ValueKind != JsonValueKind.Object)
            {
                return ("unknown", null, space);
            }

            // { "type": { … } } is the same as the inner one.
            if (JsonText.Get(schema, "type") is { ValueKind: JsonValueKind.Object } inner && JsonText.Of(schema, "name") is null)
            {
                return Resolve(inner, space);
            }

            var type = JsonText.Of(schema, "type") ?? "unknown";
            if (_known.ContainsKey(FullName(type, space)) || _known.ContainsKey(type))
            {
                return Resolve(JsonText.Get(schema, "type")!.Value, space);
            }

            if (JsonText.Of(schema, "name") is not { } own || type is not ("record" or "error" or "enum" or "fixed"))
            {
                return (type, schema, space);
            }

            var full = FullName(own, JsonText.Of(schema, "namespace") ?? space);
            var outer = full.Contains('.', StringComparison.Ordinal) ? full[..full.LastIndexOf('.')] : null;
            _known[full] = (schema, outer);
            return (full, schema, outer);
        }
    }
}
