using System.Text.Json;
using System.Text.Json.Nodes;
using Levante.AuditMesh.Domain;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Levante.AuditMesh.Host.Api;

internal static class OpenApiExtensions
{
    public const string Document = "v1";
    private const string Scheme = "accessToken";

    public static void AddAuditOpenApi(this IServiceCollection services) => services.AddOpenApi(Document, static options =>
    {
        options.AddDocumentTransformer(static (document, _, _) =>
        {
            document.Info = new OpenApiInfo { Title = "Levante.AuditMesh", Version = Document };
            // The address depends on the installation.
            document.Servers = [];
            document.Components ??= new OpenApiComponents();
            document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
            document.Components.SecuritySchemes[Scheme] = new OpenApiSecurityScheme { Type = SecuritySchemeType.Http, Scheme = "bearer" };
            document.Security = [new OpenApiSecurityRequirement { [new OpenApiSecuritySchemeReference(Scheme, document)] = [] }];
            return Task.CompletedTask;
        });
        // Generators of clients do not know a newer version yet.
        options.OpenApiVersion = OpenApiSpecVersion.OpenApi3_1;
        options.CreateSchemaReferenceId = static type => IsText(type.Type) || FindChoices(type.Type) is not null ? null : OpenApiOptions.CreateDefaultSchemaReferenceId(type);
        // These types are written as text by their own converters, which the generator cannot look into.
        options.AddSchemaTransformer(static (schema, context, _) =>
        {
            var type = context.JsonTypeInfo.Type;
            if (IsText(type))
            {
                schema.Type = Nullable.GetUnderlyingType(type) is null ? JsonSchemaType.String : JsonSchemaType.String | JsonSchemaType.Null;
            }
            else if (context.JsonTypeInfo.ElementType is { } element && IsText(element))
            {
                schema.Items = new OpenApiSchema { Type = JsonSchemaType.String };
            }
            else if ((FindChoices(type) ?? FindChoices(context.ParameterDescription?.ParameterDescriptor?.ParameterType)) is { } choices)
            {
                (schema.Type, schema.Properties, schema.AdditionalPropertiesAllowed, schema.Description) = (JsonSchemaType.String, null, true, null);
                schema.Enum = [.. choices.Select(static name => (JsonNode)JsonNamingPolicy.CamelCase.ConvertName(name))];
            }

            return Task.CompletedTask;
        });
    });

    private static bool IsText(Type type) => (Nullable.GetUnderlyingType(type) ?? type) is var known
        && (known == typeof(WorkspaceId) || known == typeof(RepositoryId) || known == typeof(CommitSha));

    private static string[]? FindChoices(Type? type)
    {
        type = type is null ? null : Nullable.GetUnderlyingType(type) ?? type;
        return type is { IsGenericType: true } && type.GetGenericTypeDefinition() == typeof(Choice<>) ? Enum.GetNames(type.GetGenericArguments()[0]) : null;
    }
}
