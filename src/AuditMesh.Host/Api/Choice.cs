using System.Text.Json;

namespace Levante.AuditMesh.Host.Api;

/// <summary>An enum in a query, written like in JSON. The framework itself expects the names of C# and accepts numbers.</summary>
internal readonly record struct Choice<T>(T Value)
    where T : struct, Enum
{
    public static bool TryParse(string? text, out Choice<T> choice)
    {
        foreach (var value in Enum.GetValues<T>())
        {
            if (JsonNamingPolicy.CamelCase.ConvertName(value.ToString()) == text)
            {
                choice = new Choice<T>(value);
                return true;
            }
        }

        choice = default;
        return false;
    }
}
