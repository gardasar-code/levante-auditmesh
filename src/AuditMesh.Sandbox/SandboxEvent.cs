using System.Text.Json;
using System.Text.Json.Serialization;

namespace Levante.AuditMesh.Sandbox;

/// <summary>
/// What the executor reports about a job, one JSON object per line. The last one is always <see cref="Finished"/>: a stream that ends
/// without it was interrupted.
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(Started), "started")]
[JsonDerivedType(typeof(Output), "output")]
[JsonDerivedType(typeof(Diagnostic), "diagnostic")]
[JsonDerivedType(typeof(Finished), "finished")]
public abstract record SandboxEvent
{
    /// <param name="Image">Digest of the image that runs.</param>
    public sealed record Started(string Image) : SandboxEvent;

    /// <summary>A line of the standard output. Untrusted text.</summary>
    public sealed record Output(string Line) : SandboxEvent;

    /// <summary>A line of the standard error. Untrusted text, never for a log.</summary>
    public sealed record Diagnostic(string Line) : SandboxEvent;

    /// <param name="Outcome">Why the job ended.</param>
    /// <param name="ExitCode">Only when the program ended itself.</param>
    public sealed record Finished(SandboxOutcome Outcome, int? ExitCode = null) : SandboxEvent;
}

public enum SandboxOutcome
{
    Exited,
    TimedOut,
    OutOfMemory,
    TooMuchOutput,

    /// <summary>The container disappeared or the runtime did not answer.</summary>
    Lost,
}

/// <param name="Name">Name of the recipe.</param>
/// <param name="Image">Digest of the image.</param>
/// <param name="HasProvider">Its jobs can call a provider. Otherwise they have no network at all.</param>
/// <param name="Problem">Why a job would be refused now. Null: it would start.</param>
public sealed record RecipeState(string Name, string Image, bool HasProvider, string? Problem);

public static class SandboxJson
{
    public static JsonSerializerOptions Options { get; } = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) },
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };
}
