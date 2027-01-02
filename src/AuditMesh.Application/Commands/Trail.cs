using System.Text.Json;

namespace Levante.AuditMesh.Application.Commands;

internal static class Trail
{
    /// <summary>The name of a value as the API writes it.</summary>
    public static string Label(Enum value) => JsonNamingPolicy.CamelCase.ConvertName(value.ToString());
}
