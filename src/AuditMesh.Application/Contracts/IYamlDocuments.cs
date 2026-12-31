using System.Text.Json;

namespace Levante.AuditMesh.Application.Contracts;

/// <summary>Reads YAML that nobody has checked.</summary>
public interface IYamlDocuments
{
    /// <exception cref="FormatException">It is not one YAML document, or it is built to need too much memory.</exception>
    JsonElement ToJson(string text);
}
