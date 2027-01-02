using Levante.AuditMesh.Application.Security;

namespace Levante.AuditMesh.Application.Commands;

/// <summary>Why a person decided so. Somebody will read it later.</summary>
internal static class PersonReason
{
    private const int MaxLength = 1000;

    /// <summary>The text without anything that looks like a credential.</summary>
    public static string Require(string? text) => !string.IsNullOrWhiteSpace(text) && text.Length <= MaxLength
        ? Redactor.Redact(text)
        : throw new InvalidCommandException($"A reason of 1 to {MaxLength} characters is required.");
}
