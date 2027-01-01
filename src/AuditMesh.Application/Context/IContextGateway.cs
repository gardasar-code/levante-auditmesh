using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Domain.Runs;

namespace Levante.AuditMesh.Application.Context;

/// <summary>The only way to an external MCP server (ADR-014). It is called by the audit itself, never by an agent.</summary>
public interface IContextGateway
{
    /// <summary>What the server offers, for an operator who decides what to approve.</summary>
    /// <exception cref="ContextException">The server cannot be asked.</exception>
    Task<ContextOffer> DiscoverAsync(ContextServerSettings server, CancellationToken ct);

    /// <returns>One answer for each question, in the same order. A failure is an answer too.</returns>
    Task<IReadOnlyList<ContextAnswer>> AskAsync(ContextServerSettings server, IReadOnlyList<ContextQuestion> questions, CancellationToken ct);
}

public sealed class ContextException(string message) : Exception(message);

/// <param name="Version">Version of the server, as it says itself.</param>
/// <param name="Capabilities">What it offers.</param>
public sealed record ContextOffer(string? Version, IReadOnlyList<ContextCapability> Capabilities);

/// <param name="Name">Name of a tool or the template of a resource.</param>
/// <param name="IsTool">Otherwise it is a resource.</param>
/// <param name="ReadOnly">The server says that the tool changes nothing.</param>
/// <param name="Digest">Hash of the complete description. It is what an operator approves.</param>
/// <param name="Description">Text of the server.</param>
public sealed record ContextCapability(string Name, bool IsTool, bool ReadOnly, string Digest, string? Description);

public sealed record ContextQuestion(ContextCapabilitySettings Capability, IReadOnlyDictionary<string, string> Arguments);

/// <param name="Status">What happened.</param>
/// <param name="Reason">Why there is no text. In our own words: a message of the server is not repeated.</param>
/// <param name="Text">The answer as it came.</param>
/// <param name="ServerVersion">Version of the server.</param>
/// <param name="Duration">Time of the call.</param>
public sealed record ContextAnswer(ContextStatus Status, string? Reason = null, string? Text = null, string? ServerVersion = null, TimeSpan Duration = default);
