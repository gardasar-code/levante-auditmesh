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
/// <param name="Runtime">Versions of its program. Null: it is never updated.</param>
public sealed record RecipeState(string Name, string Image, bool HasProvider, string? Problem, RuntimeState? Runtime = null);

/// <param name="Policy">When another version is installed.</param>
/// <param name="Version">The version new jobs use. Null: not measured yet.</param>
/// <param name="Previous">The version a rollback leads to.</param>
/// <param name="Updating">The version that is being installed.</param>
/// <param name="Events">The newest first.</param>
public sealed record RuntimeState(string Policy, string? Version, string? Previous, string? Updating, IReadOnlyList<RuntimeEvent> Events);

/// <param name="At">When it happened.</param>
/// <param name="Kind">What happened.</param>
/// <param name="Version">The version it is about.</param>
/// <param name="Detail">A reason, or the hash of the package. Written by the executor and not by a program.</param>
public sealed record RuntimeEvent(DateTimeOffset At, RuntimeEventKind Kind, string? Version, string? Detail);

public enum RuntimeEventKind
{
    /// <summary>The version of the image of the settings became known.</summary>
    Measured,
    Activated,

    /// <summary>The version from before is still in use.</summary>
    Failed,
    RolledBack,

    /// <summary>The executor stopped during an update. Nothing was changed.</summary>
    Interrupted,
}

/// <param name="Version">Null: the newest one, or the one of the settings.</param>
public sealed record UpdateRequest(string? Version = null);

public static class SandboxJson
{
    public static JsonSerializerOptions Options { get; } = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) },
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };
}
