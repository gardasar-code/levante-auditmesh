using System.Security.Cryptography;
using System.Text;
using Levante.AuditMesh.Application.Planning;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Findings;

namespace Levante.AuditMesh.Application.Findings;

/// <summary>
/// The identity of a defect (ADR-011): workspace, rule and one symbol in every repository it touches. Lines, words, severity and dates are
/// not a part of it. Other quoted places are not either: an agent does not always name the same ones.
/// </summary>
public static class FindingIdentity
{
    public static string Fingerprint(WorkspaceId workspace, string rule, IReadOnlyList<EvidenceAnchor> anchors)
    {
        var text = new StringBuilder("finding/1").Append('\0').Append(workspace).Append('\0').Append(rule);
        foreach (var anchor in Main(anchors))
        {
            // A full name of C# is unique in a repository, so a file can be moved. In other languages it is unique in the
            // file only, and every program has its own code outside of declarations.
            text.Append('\0').Append(anchor.Repository).Append('\0')
                .Append(FileClassifier.LanguageOf(anchor.Path) == SourceLanguage.CSharp && anchor.Symbol != EvidenceAnchor.TopLevel ? string.Empty : anchor.Path).Append('\0').Append(anchor.Symbol);
        }

        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
    }

    /// <summary>The first quoted symbol of every repository.</summary>
    public static IReadOnlyList<EvidenceAnchor> Main(IReadOnlyList<EvidenceAnchor> anchors) =>
        [.. anchors.Where(static item => item.Symbol is not null).GroupBy(static item => item.Repository).Select(static group => group.First())
            .OrderBy(static item => item.Repository.Value, StringComparer.Ordinal)];
}
