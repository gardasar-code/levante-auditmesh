using System.Text;
using Levante.AuditMesh.Application.Publishing;
using Levante.AuditMesh.Application.Reports;

namespace Levante.AuditMesh.Application.Repairs;

/// <summary>What people of the repository read. Words of an agent cannot mention people, close issues or run a command of the server.</summary>
internal static class PatchText
{
    private const int MaxTitle = 150;

    /// <summary>It stays in the history of the repository, so it holds no words of an agent.</summary>
    public static string Message(PatchFile file) => $"Repair {file.Rule} (Levante.AuditMesh patch {file.PatchId})";

    public static string Title(PatchFile file)
    {
        var title = IssueText.Escape(file.Title).Replace("\\", string.Empty, StringComparison.Ordinal);
        return $"Repair: {(title.Length > MaxTitle ? title[..MaxTitle] + "…" : title)}";
    }

    public static string Body(PatchFile file, string approvedBy)
    {
        var text = new StringBuilder()
            .Append("An agent of Levante.AuditMesh wrote this change. **Review it like the change of a stranger**: nobody but a test and the person who allowed to publish it has looked at it.\n\n")
            .Append("- **Defect:** ").Append(IssueText.Escape(file.Title)).Append(" (`").Append(Code(file.Rule)).Append("`)\n")
            .Append("- **Made for:** `").Append(file.Commit.Value).Append("`\n")
            .Append("- **Test:** ").Append(file.CheckReason).Append(" No other test was run.\n")
            .Append("- **What the agent says about it:** ").Append(IssueText.Escape(file.Summary)).Append('\n')
            .Append("- **Allowed by:** ").Append(IssueText.Escape(approvedBy)).Append("\n\nFiles:\n\n");
        foreach (var item in file.Files)
        {
            text.Append("- `").Append(Code(item.Path)).Append("`\n");
        }

        return text.Append("\nIt is not merged automatically. If the branch has moved, let the finding be checked again instead of resolving conflicts here.\n\n<!-- auditmesh-patch: ")
            .Append(file.PatchId).Append(" -->\n").ToString();
    }

    private static string Code(string text) => PlainText.Clean(text).Replace('`', '?');
}
