using System.Text.Json;
using System.Text.RegularExpressions;
using Levante.AuditMesh.Application.Graph;
using Levante.AuditMesh.Domain.Graph;

namespace Levante.AuditMesh.Application.Contracts;

/// <summary>Turns every operation of an OpenAPI 3 document into a contract of its own.</summary>
public static partial class OpenApiReader
{
    public static bool Fits(JsonElement root) => JsonText.Of(root, "openapi")?.StartsWith("3.", StringComparison.Ordinal) == true && JsonText.Get(root, "paths") is not null;

    /// <param name="root">The document.</param>
    /// <param name="path">Its file.</param>
    /// <param name="line">Finds the line where a route is written.</param>
    public static IEnumerable<ContractSchema> Read(JsonElement root, string path, Func<string, int> line)
    {
        var schemas = new JsonSchemaReader(root);
        var budget = new SchemaBudget();
        var version = JsonText.Get(root, "info") is { } info ? JsonText.Of(info, "version") : null;
        foreach (var route in JsonText.Object(root, "paths"))
        {
            if (ContractFacts.NormalizeRoute(route.Name) is not { } normalized || schemas.Resolve(route.Value) is not { ValueKind: JsonValueKind.Object } item)
            {
                continue;
            }

            foreach (var method in item.EnumerateObject().Where(static member => HttpMethod().IsMatch(member.Name)))
            {
                var elements = new SchemaElements(budget);
                ReadParameters(elements, schemas, route.Name, [.. JsonText.Array(item, "parameters"), .. JsonText.Array(method.Value, "parameters")]);
                ReadContent(elements, schemas, JsonText.Get(method.Value, "requestBody"), "body", null, SchemaRole.Input);
                foreach (var response in JsonText.Object(method.Value, "responses"))
                {
                    var key = $"response {response.Name}";
                    // An error can come and go. A consumer has to expect it anyway.
                    elements.Add(new SchemaElement { Key = key, Name = key, Role = SchemaRole.Output, Type = SchemaComparer.Answer, Required = response.Name.StartsWith('2') });
                    ReadContent(elements, schemas, response.Value, key + " body", key, SchemaRole.Output);
                }

                if ((JsonText.Get(method.Value, "security") ?? JsonText.Get(root, "security")) is { } security && security.GetRawText() is not "[]")
                {
                    elements.Add(new SchemaElement { Key = "security", Name = "security", Role = SchemaRole.Input, Type = JsonSerializer.Serialize(security), Required = true });
                }

                yield return new ContractSchema
                {
                    Type = ContractType.Http,
                    Contract = $"{method.Name.ToUpperInvariant()} {normalized}",
                    Format = SchemaFormat.Json,
                    Version = version,
                    Path = path,
                    Line = line(route.Name),
                    Elements = elements,
                };
            }
        }
    }

    private static void ReadParameters(SchemaElements elements, JsonSchemaReader schemas, string route, List<JsonElement> parameters)
    {
        // The name in a path is only for people, the place counts.
        List<string> places = [.. PathParameter().Matches(route).Select(static match => match.Groups[1].Value)];
        Dictionary<string, (JsonElement Value, string Name, string Place)> found = new(StringComparer.Ordinal);
        foreach (var reference in parameters)
        {
            if (schemas.Resolve(reference) is not { } parameter || JsonText.Of(parameter, "name") is not { } name || JsonText.Of(parameter, "in") is not { } place)
            {
                elements.Skip("A parameter is described outside of the file.", outside: true);
                continue;
            }

            // A parameter of the operation replaces the one of the path.
            found[place == "path" ? $"path {places.IndexOf(name) + 1}" : $"{place} {(place == "header" ? name.ToLowerInvariant() : name)}"] = (parameter, name, place);
        }

        foreach (var (key, (parameter, name, place)) in found)
        {
            var required = place == "path" || JsonText.Get(parameter, "required") is { ValueKind: JsonValueKind.True };
            if (JsonText.Get(parameter, "schema") is { } schema)
            {
                schemas.Read(elements, schema, key, null, $"{place} {name}", SchemaRole.Input, required);
            }
            else
            {
                elements.Skip($"{place} {name}: The parameter has no schema.");
            }
        }
    }

    private static void ReadContent(SchemaElements elements, JsonSchemaReader schemas, JsonElement? holder, string key, string? parent, SchemaRole role)
    {
        if (holder is null)
        {
            return;
        }

        if (schemas.Resolve(holder.Value) is not { } resolved)
        {
            elements.Skip($"{key}: It is described outside of the file.", outside: true);
            return;
        }

        var required = role == SchemaRole.Output || JsonText.Get(resolved, "required") is { ValueKind: JsonValueKind.True };
        foreach (var media in JsonText.Object(resolved, "content"))
        {
            // Names of media types do not depend on the case and can have parameters.
            var type = media.Name.Split(';')[0].Trim().ToLowerInvariant();
            if (type is "application/json" or "text/json" && elements.Find(key) is not null)
            {
                continue;
            }

            var own = type is "application/json" or "text/json" ? key : $"{key} {type}";
            if (JsonMedia().IsMatch(type) && JsonText.Get(media.Value, "schema") is { } schema)
            {
                schemas.Read(elements, schema, own, parent, own, role, required);
            }
            else
            {
                elements.Add(new SchemaElement { Key = own, Parent = parent, Name = own, Role = role, Type = type, Required = required });
            }
        }
    }

    [GeneratedRegex(@"\A(get|post|put|delete|patch)\z", RegexOptions.NonBacktracking | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex HttpMethod();

    [GeneratedRegex(@"\{([^}]*)\}", RegexOptions.NonBacktracking)]
    private static partial Regex PathParameter();

    [GeneratedRegex(@"\A(application|text)/([^/]+\+)?json\z", RegexOptions.NonBacktracking)]
    private static partial Regex JsonMedia();
}
