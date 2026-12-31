using System.Text.Json;
using System.Text.Json.Serialization;
using Levante.AuditMesh.Domain;

namespace Levante.AuditMesh.Application;

/// <summary>One JSON form for the API, MCP, stored documents and hashes.</summary>
public static class AuditMeshJson
{
    public static JsonSerializerOptions Options { get; } = Create();

    public static void Configure(JsonSerializerOptions options)
    {
        options.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
        options.UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow;
        options.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false));
        options.Converters.Add(new TextValueConverter<CommitSha>());
        options.Converters.Add(new TextValueConverter<RepositoryId>());
        options.Converters.Add(new TextValueConverter<SecretRef>());
        options.Converters.Add(new TextValueConverter<WorkspaceId>());
    }

    private static JsonSerializerOptions Create()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        Configure(options);
        options.MakeReadOnly(populateMissingResolver: true);
        return options;
    }

    private sealed class TextValueConverter<T> : JsonConverter<T>
        where T : struct, ITextValue<T>
    {
        public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            try
            {
                return T.Parse(reader.GetString() ?? string.Empty);
            }
            catch (Exception exception) when (exception is FormatException or InvalidOperationException)
            {
                throw new JsonException(exception.Message, exception);
            }
        }

        public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) =>
            writer.WriteStringValue(value.Value);
    }
}
