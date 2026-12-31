using System.Text.Json;

namespace Levante.AuditMesh.Application.Contracts;

/// <summary>
/// Reads JSON Schema as it is used by OpenAPI, AsyncAPI and files of a registry. References are followed only inside of the document.
/// What the reader does not know is named and never counts as equal.
/// </summary>
/// <param name="root">The document that references start from.</param>
public sealed class JsonSchemaReader(JsonElement root)
{
    /// <summary>Words that change what is allowed in a way that is not compared.</summary>
    private static readonly string[] NotCompared =
        ["not", "if", "then", "else", "patternProperties", "dependentSchemas", "dependentRequired", "prefixItems", "contains", "propertyNames", "unevaluatedProperties", "unevaluatedItems", "$dynamicRef"];

    private static readonly string[] LimitWords =
    [
        "minimum", "maximum", "exclusiveMinimum", "exclusiveMaximum", "multipleOf", "minLength", "maxLength", "pattern", "minItems", "maxItems", "uniqueItems", "minProperties", "maxProperties",
    ];

    private readonly Dictionary<string, JsonElement?> _targets = new(StringComparer.Ordinal);

    public void Read(SchemaElements elements, JsonElement schema, string key, string? parent, string name, SchemaRole role, bool required) =>
        Read(elements, schema, key, parent, name, role, required, []);

    /// <summary>Follows references. Null when the target is somewhere else, is missing or never ends.</summary>
    public JsonElement? Resolve(JsonElement element)
    {
        for (var step = 0; step < 10; step++)
        {
            if (JsonText.Of(element, "$ref") is not { } reference)
            {
                return element;
            }

            if (Find(reference) is not { } target)
            {
                return null;
            }

            element = target;
        }

        return null;
    }

    private void Read(SchemaElements elements, JsonElement schema, string key, string? parent, string name, SchemaRole role, bool required, List<string> open)
    {
        var shape = new Shape();
        var before = open.Count;
        Collect(schema, shape, open, 0);
        foreach (var reason in shape.NotUnderstood)
        {
            elements.Skip($"{name}: {reason}");
        }

        foreach (var reason in shape.Outside)
        {
            elements.Skip($"{name}: {reason}", outside: true);
        }

        var type = shape.Recursive ? "recursive"
            : shape.Choices.Count > 0 ? "one of " + string.Join(", ", shape.Choices.Select(static item => item.Name).Order(StringComparer.Ordinal))
            : shape.Types.Count > 0 ? string.Join(" or ", shape.Types) + (shape.Format is null ? string.Empty : "/" + shape.Format)
            : shape.Properties.Count > 0 ? "object" : "any";
        var added = elements.Add(new SchemaElement
        {
            Key = key,
            Parent = parent,
            Name = name,
            Role = role,
            Type = type,
            Required = required,
            Nullable = shape.Nullable,
            Values = shape.Values ?? [],
            Limits = shape.Limits.Count == 0 ? null : string.Join("; ", shape.Limits.Order(StringComparer.Ordinal)),
        });
        if (added && open.Count < SchemaElements.MaxDepth * 2)
        {
            foreach (var (property, value) in shape.Properties)
            {
                Read(elements, value, $"{key}.{property}", key, $"{name}.{property}", role, shape.Required.Contains(property), open);
            }

            if (shape.Items is { } items)
            {
                Read(elements, items, key + "[]", key, name + "[]", role, true, open);
            }

            if (shape.Additional is { } additional)
            {
                Read(elements, additional, key + "{}", key, name + "{}", role, false, open);
            }

            foreach (var (choice, value) in shape.Choices)
            {
                Read(elements, value, $"{key}<{choice}>", key, $"{name}<{choice}>", role, true, open);
            }
        }
        else if (added)
        {
            elements.Skip($"{name}: The schema is nested too deeply.");
        }

        open.RemoveRange(before, open.Count - before);
    }

    /// <summary>Joins a schema with everything that <c>$ref</c> and <c>allOf</c> add to it.</summary>
    private void Collect(JsonElement schema, Shape shape, List<string> open, int depth)
    {
        if (schema.ValueKind != JsonValueKind.Object)
        {
            // "true" allows everything, "false" nothing.
            if (schema.ValueKind != JsonValueKind.True)
            {
                shape.NotUnderstood.Add("The schema is not an object.");
            }

            return;
        }

        if (depth > SchemaElements.MaxDepth)
        {
            shape.NotUnderstood.Add("The schema is nested too deeply.");
            return;
        }

        if (JsonText.Of(schema, "$ref") is { } reference)
        {
            if (open.Contains(reference))
            {
                shape.Recursive = true;
                return;
            }

            if (Find(reference) is not { } target)
            {
                shape.Outside.Add($"The reference {reference} leads out of the file or to nothing.");
                return;
            }

            open.Add(reference);
            Collect(target, shape, open, depth + 1);
        }

        foreach (var word in NotCompared.Where(word => schema.TryGetProperty(word, out _)))
        {
            shape.NotUnderstood.Add($"'{word}' is not compared.");
        }

        ReadType(schema, shape);
        foreach (var word in LimitWords)
        {
            if (schema.TryGetProperty(word, out var limit))
            {
                shape.Limits.Add($"{word} {limit.GetRawText()}");
            }
        }

        if (schema.TryGetProperty("properties", out var properties) && properties.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in properties.EnumerateObject())
            {
                if (!shape.Properties.TryAdd(property.Name, property.Value) && shape.Properties[property.Name].GetRawText() != property.Value.GetRawText())
                {
                    shape.NotUnderstood.Add($"'{property.Name}' is described twice.");
                }
            }
        }

        foreach (var name in JsonText.Array(schema, "required").Where(static item => item.ValueKind == JsonValueKind.String))
        {
            shape.Required.Add(name.GetString()!);
        }

        shape.Items = schema.TryGetProperty("items", out var items) ? items : shape.Items;
        if (schema.TryGetProperty("additionalProperties", out var additional))
        {
            if (additional.ValueKind == JsonValueKind.Object)
            {
                shape.Additional = additional;
            }
            else if (additional.ValueKind == JsonValueKind.False)
            {
                shape.Limits.Add("no other properties");
            }
        }

        foreach (var part in JsonText.Array(schema, "allOf"))
        {
            Collect(part, shape, open, depth + 1);
        }

        ReadChoices(schema, shape, open, depth);
    }

    private static void ReadType(JsonElement schema, Shape shape)
    {
        shape.Nullable |= schema.TryGetProperty("nullable", out var nullable) && nullable.ValueKind == JsonValueKind.True;
        if (schema.TryGetProperty("type", out var type))
        {
            foreach (var item in type.ValueKind == JsonValueKind.Array ? type.EnumerateArray().ToList() : [type])
            {
                if (item.ValueKind == JsonValueKind.String && item.GetString() is { } name)
                {
                    if (name == "null")
                    {
                        shape.Nullable = true;
                    }
                    else
                    {
                        shape.Types.Add(name);
                    }
                }
            }
        }

        shape.Format = JsonText.Of(schema, "format") ?? shape.Format;
        List<JsonElement> values = [.. JsonText.Array(schema, "enum")];
        if (schema.TryGetProperty("const", out var constant))
        {
            values = [constant];
        }

        if (values.Count > 0)
        {
            shape.Nullable |= values.Exists(static value => value.ValueKind == JsonValueKind.Null);
            shape.Values = [.. values.Where(static value => value.ValueKind != JsonValueKind.Null).Select(static value => value.ValueKind == JsonValueKind.String ? value.GetString()! : value.GetRawText())];
        }
    }

    private void ReadChoices(JsonElement schema, Shape shape, List<string> open, int depth)
    {
        foreach (var word in (string[])["oneOf", "anyOf"])
        {
            List<JsonElement> choices = [.. JsonText.Array(schema, word)];
            // A choice with null is the way to write that a value can be null.
            shape.Nullable |= choices.RemoveAll(static item => JsonText.Of(item, "type") == "null") > 0;
            if (choices.Count == 1)
            {
                Collect(choices[0], shape, open, depth + 1);
                continue;
            }

            for (var index = 0; index < choices.Count; index++)
            {
                var name = JsonText.Of(choices[index], "$ref") is { } reference ? reference[(reference.LastIndexOf('/') + 1)..]
                    : JsonText.Of(choices[index], "title") ?? JsonText.Of(choices[index], "type") ?? "choice";
                shape.Choices.Add((shape.Choices.Exists(item => item.Name == name) ? $"{name} {index + 1}" : name, choices[index]));
            }
        }
    }

    private JsonElement? Find(string reference)
    {
        if (!_targets.TryGetValue(reference, out var target))
        {
            _targets[reference] = target = Search(reference);
        }

        return target;
    }

    private JsonElement? Search(string reference)
    {
        if (reference == "#")
        {
            return root;
        }

        if (!reference.StartsWith("#/", StringComparison.Ordinal))
        {
            return null;
        }

        var current = root;
        foreach (var part in reference[2..].Split('/'))
        {
            var name = Uri.UnescapeDataString(part).Replace("~1", "/", StringComparison.Ordinal).Replace("~0", "~", StringComparison.Ordinal);
            if (current.ValueKind != JsonValueKind.Object || !current.TryGetProperty(name, out current))
            {
                return null;
            }
        }

        return current;
    }

    private sealed class Shape
    {
        public SortedSet<string> Types { get; } = new(StringComparer.Ordinal);

        public string? Format { get; set; }

        public bool Nullable { get; set; }

        public bool Recursive { get; set; }

        public IReadOnlyList<string>? Values { get; set; }

        public HashSet<string> Limits { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, JsonElement> Properties { get; } = new(StringComparer.Ordinal);

        public HashSet<string> Required { get; } = new(StringComparer.Ordinal);

        public JsonElement? Items { get; set; }

        public JsonElement? Additional { get; set; }

        public List<(string Name, JsonElement Schema)> Choices { get; } = [];

        public List<string> NotUnderstood { get; } = [];

        public List<string> Outside { get; } = [];
    }
}

/// <summary>Reads members of a document that nobody has checked.</summary>
internal static class JsonText
{
    public static string? Of(JsonElement element, string name) =>
        Get(element, name) is { ValueKind: JsonValueKind.String } value ? value.GetString() : null;

    public static JsonElement? Get(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) ? value : null;

    public static IEnumerable<JsonElement> Array(JsonElement element, string name) =>
        Get(element, name) is { ValueKind: JsonValueKind.Array } value ? value.EnumerateArray() : [];

    public static IEnumerable<JsonProperty> Object(JsonElement element, string name) =>
        Get(element, name) is { ValueKind: JsonValueKind.Object } value ? value.EnumerateObject() : [];
}
