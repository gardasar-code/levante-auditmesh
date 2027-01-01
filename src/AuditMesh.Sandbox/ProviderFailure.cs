using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Levante.AuditMesh.Sandbox;

/// <summary>
/// A failure of a provider for a program that repeats calls by itself and cannot be told not to. The gateway hides the status and the text
/// from the program, which looks for words like "rate limit", and the adapter of the Host reads them from its output.
/// </summary>
/// <param name="Status">What the provider answered. 502: nothing usable.</param>
/// <param name="RetryAfter">Seconds the provider asked to wait.</param>
/// <param name="Body">What it said, if it was JSON.</param>
public sealed record ProviderFailure(int Status, long? RetryAfter, JsonElement? Body)
{
    /// <summary>"Failed Dependency": programs repeat after 408, 409, 429 and 5xx, but not after this.</summary>
    public const int WrappedStatus = 424;

    private const string Mark = "auditmesh:";

    public static ProviderFailure Create(int status, long? retryAfter, ReadOnlySpan<byte> body)
    {
        try
        {
            return new ProviderFailure(status, retryAfter, JsonElement.Parse(body));
        }
        catch (JsonException)
        {
            // An error page, or a text that was cut. The status is enough.
            return new ProviderFailure(status, retryAfter, null);
        }
    }

    /// <summary>The form of an error of the Chat Completions API.</summary>
    public string Wrap() => new JsonObject { ["error"] = new JsonObject { ["message"] = Mark + Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(this, SandboxJson.Options)) } }.ToJsonString();

    /// <summary>Null: the gateway did not write this.</summary>
    public static ProviderFailure? Unwrap(string? message)
    {
        if (message?.StartsWith(Mark, StringComparison.Ordinal) != true)
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<ProviderFailure>(Encoding.UTF8.GetString(Convert.FromBase64String(message[Mark.Length..])), SandboxJson.Options);
        }
        catch (Exception exception) when (exception is FormatException or JsonException)
        {
            return null;
        }
    }
}
