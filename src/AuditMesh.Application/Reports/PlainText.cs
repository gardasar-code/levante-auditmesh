using System.Globalization;
using Levante.AuditMesh.Application.Security;

namespace Levante.AuditMesh.Application.Reports;

/// <summary>Text of an agent or a repository for a reader outside: one line, no credentials, nothing invisible.</summary>
public static class PlainText
{
    public static string Clean(string text) => string.Join(
        ' ',
        string.Concat(Redactor.Redact(text).Where(static symbol => char.IsWhiteSpace(symbol) || char.GetUnicodeCategory(symbol) is not (UnicodeCategory.Control or UnicodeCategory.Format)))
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
