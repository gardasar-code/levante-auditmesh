using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Levante.AuditMesh.Application.Queries;
using Levante.AuditMesh.Domain.Graph;

namespace Levante.AuditMesh.Application.Reports;

/// <summary>
/// The report for people. Titles, texts and paths come from agents and repositories. They are written so that they cannot become a link,
/// a picture, HTML, a heading or a mention of somebody.
/// </summary>
public static partial class MarkdownReport
{
    public static string Write(RunReport report)
    {
        var text = new StringBuilder();
        Line($"# Audit of {Escape(report.Workspace.Value)}");
        Line();
        Line($"Run `{report.RunId}`, {Name(report.Mode)}, requested by {Escape(report.RequestedBy)}, {Time(report.GeneratedAt)}.");
        Line();
        if (report.Proposal is { } proposal)
        {
            Line($"This is a proposed change, number {proposal}. Only the files around it were checked, no tests were run, and no finding was changed. \"new\" was not known before, \"resolved\" would be fixed.");
            Line();
        }

        Line(report.Incomplete is null
            ? "Everything planned was checked. This does not mean that the code has no defects."
            : $"**Not complete.** {Escape(report.Incomplete)}");
        Line();
        if (report.Usage.Count == 0)
        {
            Line(report.Coverage.Units.Reused > 0
                ? "No agent was called: nothing has changed since an earlier check, and its results still hold."
                : "No agent was called.");
            Line();
        }

        Line("| Repository | Branch | Commit |");
        Line("|---|---|---|");
        foreach (var item in report.Snapshots)
        {
            Line($"| {Escape(item.Repository.Value)} | {Escape(item.Ref)} | `{item.Commit}` |");
        }

        Line();
        Line($"## Findings: {report.Findings.Count}");
        Line();
        if (report.Findings.Count == 0)
        {
            Line("Nothing was confirmed or changed.");
            Line();
        }

        foreach (var item in report.Findings)
        {
            var ((change, finding, statement), alerts) = (item, item.Alerts);
            Line($"### {Name(finding.Severity)}: {Escape(finding.Title)}");
            Line();
            Line($"`{finding.Rule}`, {Name(change)}, confidence {Name(finding.Confidence)}, id `{finding.Id}`");
            Line();
            foreach (var place in statement.Places)
            {
                Line($"- {Code($"{place.Repository}: {place.Path}:{place.StartLine}-{place.EndLine}")} at `{place.Commit.Value[..12]}`");
            }

            Line($"- **Cause:** {Escape(statement.RootCause)}");
            Line($"- **Trigger:** {Escape(statement.Trigger)}");
            Line($"- **Expected:** {Escape(statement.Expected)}");
            Line($"- **Observed:** {Escape(statement.Observed)}");
            Line($"- **Impact:** {Escape(statement.Impact)}");
            Line($"- **Check:** {Escape(statement.Check)}");
            List("Against it", statement.CounterEvidence);
            List("Taken for granted", statement.Assumptions);
            Line($"- **Evidence:** `{statement.Artifact}`");
            if (alerts.Count > 0)
            {
                Line($"- **Alerts at the same place:** {Escape(string.Join(", ", alerts))}");
            }

            if (statement.Test is { } test)
            {
                Line($"- **Regression test:** {Name(test.Outcome)}. {Escape(test.Reason)}{(test.Artifact is { } artifact ? $" `{artifact}`" : string.Empty)}");
            }

            Line();
        }

        WriteUndecided(report.Undecided, report.Coverage.Candidates.Inconclusive);
        WriteContracts(report.Contracts);
        WriteCoverage(report);
        WriteContext(report.Context);
        WriteAlerts(report.Alerts);
        WriteUsage(report.Usage);
        Line("## Evidence files");
        Line();
        Line("| SHA-256 | Bytes | Kept until |");
        Line("|---|---|---|");
        foreach (var item in report.Artifacts)
        {
            Line($"| `{item.Sha256}` | {item.Size} | {Time(item.ExpiresAt)} |");
        }

        return text.ToString();

        void List(string name, IReadOnlyList<string> items)
        {
            if (items.Count > 0)
            {
                Line($"- **{name}:** {string.Join(' ', items.Select(Escape))}");
            }
        }

        void WriteUndecided(IReadOnlyList<RunStatementView> statements, int count)
        {
            if (statements.Count == 0)
            {
                return;
            }

            Line($"## Undecided statements: {count}");
            Line();
            Line("The check could neither confirm nor refute them, so they are not findings. A person who knows the code can often decide at once.");
            Line();
            foreach (var item in statements)
            {
                Line($"- **{Name(item.Severity)}: {Escape(item.Title)}** `{item.Rule}`{string.Concat(item.Places.Take(1).Select(static place => $", {Code($"{place.Repository}: {place.Path}:{place.StartLine}-{place.EndLine}")}"))}");
                if (item.Reason is { } reason)
                {
                    Line($"  - Why: {Escape(reason)}");
                }

                if (item.Missing.Count > 0)
                {
                    Line($"  - Would settle it: {string.Join(' ', item.Missing.Select(Escape))}");
                }
            }

            if (count > statements.Count)
            {
                Line($"- And {count - statements.Count} more.");
            }

            Line();
        }

        void WriteContracts(IReadOnlyList<ReportContract> contracts)
        {
            if (contracts.Count == 0)
            {
                return;
            }

            Line("## Changed contracts");
            Line();
            Line("A program compared the descriptions of the contracts. It does not know whether a consumer uses the changed part, so this is not a finding.");
            Line();
            Line("| Contract | Consumer | Provider | Result | Before | After | What changed |");
            Line("|---|---|---|---|---|---|---|");
            foreach (var item in contracts)
            {
                var comparison = item.Comparison;
                var changes = comparison.Changes.Where(static change => change.Effect >= Compatibility.Unknown).ToList();
                var more = changes.Count - 5 + comparison.MoreChanges;
                Line($"| {Escape(item.Contract)}, {Name(item.Type)} | {Escape(item.Consumer?.Value ?? "none in this audit")} | {Escape(item.Provider?.Value ?? "unknown")} | {Name(comparison.Result)} "
                    + $"| {Place(comparison.Before)} | {(comparison.After is { } after ? Place(after) : "gone")} "
                    + $"| {string.Join(' ', changes.Take(5).Select(static change => $"{Escape(change.Element)}: {Escape(change.Text)}").Concat(comparison.NotCompared.Take(3).Select(static reason => $"Not compared: {Escape(reason)}")))}"
                    + $"{(more > 0 ? $" And {more} more." : string.Empty)} |");
            }

            Line();

            static string Place(SchemaPlace place) => $"{Escape($"{place.Repository}: {place.Path}")} at `{place.Commit.Value[..12]}`";
        }

        void WriteCoverage(RunReport source)
        {
            var (units, candidates) = (source.Coverage.Units, source.Coverage.Candidates);
            Line("## Coverage");
            Line();
            Line($"- Units: {units.Checked} checked, {units.Reused} unchanged since an earlier check, {units.Deferred} deferred, {units.Failed} failed");
            if (source.Coverage.Elsewhere > 0)
            {
                Line($"- Of those without a result, {source.Coverage.Elsewhere} were checked with the same content by another audit");
            }

            if (source.Coverage.Profiles.Count > 0)
            {
                Line($"- Looked for: {string.Join(", ", source.Coverage.Profiles.Select(static item => $"{Escape(item.Profile)} ({item.Units.Checked + item.Units.Reused} of {item.Units.Planned + item.Units.Checked + item.Units.Reused + item.Units.Deferred + item.Units.Failed} units)"))}");
            }

            Line($"- Statements of the agents: {candidates.Confirmed} confirmed, {candidates.Refuted} refuted, {candidates.Inconclusive} undecided, {candidates.Rejected} without real evidence");
            Line($"- Links between repositories: {source.Links.Current} current, {source.Links.ConsumerOlder} with an older package, {source.Links.Weak} weak, {source.Links.Unknown} unknown. Offered without a known consumer: {source.Links.WithoutConsumer}");
            Line();
            Line("| Gap | Reason | Files |");
            Line("|---|---|---|");
            foreach (var gap in source.Coverage.Gaps)
            {
                Line($"| {Escape(gap.Repository.Value)}, {Name(gap.Kind)} | {Escape(gap.Reason)} | {gap.Files} |");
            }

            Line();
        }

        void WriteContext(IReadOnlyList<ContextView> context)
        {
            if (context.Count == 0)
            {
                return;
            }

            Line("## External sources");
            Line();
            Line("They explain contracts and code to the agents. No finding is proven by them.");
            Line();
            Line("| Source | Question | Result | Asked at |");
            Line("|---|---|---|---|");
            foreach (var item in context)
            {
                Line($"| {Escape(item.Server)}, {Escape(item.Capability)} | {Escape(string.Join(", ", item.Arguments.Values))} | {Name(item.Status)}{(item.Reason is null ? string.Empty : ": " + Escape(item.Reason))} | {Time(item.RequestedAt)} |");
            }

            Line();
        }

        void WriteAlerts(IReadOnlyList<AlertUseView> uses)
        {
            if (uses.Count == 0)
            {
                return;
            }

            Line("## Static analysis");
            Line();
            Line("Alerts are hints for the agents. One without a finding is neither confirmed nor refuted.");
            Line();
            Line("| Repository | Tool | Used | At a finding | Outdated | In files not analyzed | Note |");
            Line("|---|---|---|---|---|---|---|");
            foreach (var item in uses)
            {
                Line($"| {Escape(item.Repository.Value)} | {Escape($"{item.Tool} {item.ToolVersion}".TrimEnd())}, source {Escape(item.Source)} | {item.Current} | {item.Matched ?? 0} | {item.Stale} | {item.Outside} | {Escape(item.Reason ?? string.Empty)} |");
            }

            Line();
        }

        void WriteUsage(IReadOnlyList<UsageView> usage)
        {
            Line("## Usage");
            Line();
            Line("As reported by the providers. What they did not report is unknown.");
            Line();
            Line("| Provider | Model | Stage | Calls | Failed | Input tokens | Output tokens | Estimate for calls without a report |");
            Line("|---|---|---|---|---|---|---|---|");
            foreach (var item in usage)
            {
                Line($"| {Escape(item.Provider)} | {Escape(item.Model ?? Configured(item.Provider))} | {Name(item.Stage)} | {item.Calls} | {item.FailedCalls} | {Tokens(item.InputTokens)} | {Tokens(item.OutputTokens)} | {item.EstimatedTokens.ToString(CultureInfo.InvariantCulture)} |");
            }

            Line();

            // A model is named only when the settings leave no doubt which one it was.
            string Configured(string provider) => report.Agents.Where(item => item.Provider == provider).Select(static item => item.Model).Distinct().ToList() is [{ } model]
                ? $"not reported, the settings ask for {model}"
                : "not reported";

            static string Tokens(long? value) => value?.ToString(CultureInfo.InvariantCulture) ?? "unknown";
        }

        void Line(string line = "") => text.Append(line).Append('\n');
    }

    public static string Escape(string text) => Special().Replace(
        string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)),
        static match => match.Value switch
        {
            "<" => "&lt;",
            ">" => "&gt;",
            "&" => "&amp;",
            // Addresses and mentions become links without any brackets.
            "@" => "&#64;",
            "://" => "&#58;//",
            "www." => "www&#46;",
            var symbol => "\\" + symbol,
        });

    private static string Code(string text) => $"`{string.Concat(text.Select(static symbol => symbol == '`' || char.IsControl(symbol) ? '?' : symbol))}`";

    internal static string Name(Enum value) => Words().Replace(value.ToString(), " $0").TrimStart().ToLowerInvariant();

    internal static string Time(DateTimeOffset value) => value.UtcDateTime.ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture);

    [GeneratedRegex(@"://|www\.|[\\`*_{}\[\]()#+\-!|~<>&@]", RegexOptions.IgnoreCase)]
    private static partial Regex Special();

    [GeneratedRegex("[A-Z]")]
    private static partial Regex Words();
}
