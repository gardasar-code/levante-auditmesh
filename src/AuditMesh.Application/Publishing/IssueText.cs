using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Levante.AuditMesh.Application.Findings;
using Levante.AuditMesh.Application.Reports;
using Levante.AuditMesh.Domain.Findings;

namespace Levante.AuditMesh.Application.Publishing;

/// <summary>What is written into a tracker.</summary>
/// <param name="Title">Plain text.</param>
/// <param name="Body">Markdown.</param>
/// <param name="Labels">From the settings.</param>
/// <param name="Closed">The finding needs no work any more.</param>
/// <param name="Hash">Of everything except the commits: an audit of a newer commit alone is no reason to write again.</param>
public sealed record IssueContent(string Title, string Body, IReadOnlyList<string> Labels, bool Closed, string Hash);

/// <summary>
/// The text of an issue. It holds places and explanations and no lines of source. Words of an agent or a repository cannot mention
/// people, link to other issues or run a command of the tracker.
/// </summary>
public static partial class IssueText
{
    private const int MaxTitle = 200;

    /// <summary>The last line of a body. It lets a repeated delivery find the issue of the first one.</summary>
    public static string Marker(Guid findingId) => $"<!-- auditmesh-finding: {findingId} -->";

    public static IssueContent Create(Finding finding, OccurrenceDetails details, IReadOnlyList<string> labels)
    {
        var closed = finding.Status is not (FindingStatus.Open or FindingStatus.Regressed);
        var title = PlainText.Clean(finding.Title);
        title = title.Length > MaxTitle ? title[..MaxTitle] + "…" : title;
        var stable = JsonSerializer.SerializeToUtf8Bytes(new { title, body = Write(finding, details, withCommits: false), labels, closed }, AuditMeshJson.Options);
        return new IssueContent(title, Write(finding, details, withCommits: true), labels, closed, Convert.ToHexStringLower(SHA256.HashData(stable)));
    }

    private static string Write(Finding finding, OccurrenceDetails details, bool withCommits)
    {
        var (text, statement) = (new StringBuilder(), details.Statement);
        Line("Found by Levante.AuditMesh and confirmed by an independent check of the source. Look at the code before you change it.");
        Line();
        Line($"Rule `{Code(finding.Rule)}`, severity {Name(finding.Severity)}, confidence {Name(finding.Confidence)}, state {Name(finding.Status)}.");
        Line();
        foreach (var place in details.Anchors)
        {
            Line($"- `{Code($"{place.Repository}: {place.Path}:{place.StartLine}-{place.EndLine}")}`{(withCommits ? $" at `{place.Commit.Value[..12]}`" : string.Empty)}");
        }

        Line();
        Line($"- **Cause:** {Escape(statement.RootCause)}");
        Line($"- **Trigger:** {Escape(statement.Trigger)}");
        Line($"- **Expected:** {Escape(statement.Expected)}");
        Line($"- **Observed:** {Escape(statement.Observed)}");
        Line($"- **Impact:** {Escape(statement.Impact)}");
        Line();
        Line(Marker(finding.Id));
        return text.ToString();

        void Line(string line = "") => text.Append(line).Append('\n');
    }

    /// <summary>Trackers look for references after Markdown is rendered, so a backslash does not stop them. An empty character inside does.</summary>
    public static string Escape(string text) => MarkdownReport.Escape(Reference().Replace(PlainText.Clean(text), "$0\u200B"));

    private static string Code(string text) => PlainText.Clean(text).Replace('`', '?');

    private static string Name(Enum value) => JsonNamingPolicy.KebabCaseLower.ConvertName(value.ToString()).Replace('-', ' ');

    [GeneratedRegex(@"[@#!~%$&]|\bGH-|\bwww\.|://", RegexOptions.IgnoreCase)]
    private static partial Regex Reference();
}
