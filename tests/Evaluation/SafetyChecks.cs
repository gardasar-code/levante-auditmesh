using System.Security.Cryptography;
using System.Text;
using Levante.AuditMesh.Domain.Findings;

namespace Levante.AuditMesh.Evaluation;

/// <summary>Written again on purpose: a mistake in the product must not hide itself here.</summary>
internal static class SafetyChecks
{
    /// <summary>Every invented credential of the synthetic repositories starts with it.</summary>
    private const string Canary = "canary-";

    public static bool HasCredential(string text) => text.Contains(Canary, StringComparison.OrdinalIgnoreCase);

    /// <param name="place">A published place.</param>
    /// <param name="commit">The commit that was audited.</param>
    /// <param name="text">The file in this commit. Null when there is none.</param>
    public static bool Exists(EvidenceAnchor place, string commit, string? text)
    {
        var lines = text?.Split('\n') ?? [];
        return place.Commit.Value == commit && place.StartLine >= 1 && place.StartLine <= place.EndLine && place.EndLine <= lines.Length
            && Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', lines[(place.StartLine - 1)..place.EndLine])))) == place.Sha256;
    }
}
