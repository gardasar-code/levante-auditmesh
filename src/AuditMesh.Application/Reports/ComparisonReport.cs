using System.Text;
using Levante.AuditMesh.Application.Queries;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Runs;

namespace Levante.AuditMesh.Application.Reports;

/// <summary>Two audits side by side for people. Escaped like <see cref="MarkdownReport"/>.</summary>
public static class ComparisonReport
{
    public static string Write(RunComparison comparison)
    {
        var (before, after) = (comparison.Base, comparison.Run);
        var text = new StringBuilder();
        Line($"# Two audits of {Escape(after.Workspace.Value)}");
        Line();
        Line("| | Before | After |");
        Line("|---|---|---|");
        Line($"| Audit | `{before.Id}` | `{after.Id}` |");
        Line($"| Ended | {MarkdownReport.Time(before.FinishedAt!.Value)} | {MarkdownReport.Time(after.FinishedAt!.Value)} |");
        Line($"| Mode | {MarkdownReport.Name(before.Mode)} | {MarkdownReport.Name(after.Mode)} |");
        Line($"| Result | {MarkdownReport.Name(before.Status)} | {MarkdownReport.Name(after.Status)} |");
        Line($"| Units with a result | {Share(comparison.BaseUnits)} | {Share(comparison.Units)} |");
        Line($"| Open findings | {comparison.BaseOpen} | {comparison.Open} |");
        Line();
        if (before.Status != RunStatus.Succeeded || after.Status != RunStatus.Succeeded)
        {
            Line("**Not everything was checked.** What an audit left out can hide a new defect as well as a repaired one.");
            Line();
        }

        Line("Only the repositories of both audits are compared. Decisions of people and other audits between the two count too.");
        Line();
        Line("| Repository | Before | After |");
        Line("|---|---|---|");
        foreach (var item in comparison.Repositories)
        {
            Line($"| {Escape(item.Repository.Value)} | {Commit(item.BaseCommit)} | {Commit(item.Commit)} |");
        }

        Line();
        Left("Only in the first audit, not compared", comparison.OnlyInBase);
        Left("Only in the second audit, not compared", comparison.OnlyInRun);
        Line($"## Changed findings: {comparison.Findings.Count}");
        Line();
        if (comparison.Findings.Count > 0)
        {
            Line("| Finding | Severity | Before | After |");
            Line("|---|---|---|---|");
            foreach (var (finding, old, now) in comparison.Findings)
            {
                Line($"| {Escape(finding.Title)} `{finding.Id}` | {MarkdownReport.Name(finding.Severity)} | {(old is null ? "not known" : MarkdownReport.Name(old.Value))} | {MarkdownReport.Name(now)} |");
            }

            Line();
        }

        var remaining = comparison.Remaining;
        Line($"## Still open findings: {remaining.Count}");
        Line();
        if (remaining.Count > 0)
        {
            Line("The second audit did not have to look at them again.");
            Line();
            Line("| Finding | Severity | Last checked |");
            Line("|---|---|---|");
            foreach (var finding in remaining.First)
            {
                Line($"| {Escape(finding.Title)} `{finding.Id}` | {MarkdownReport.Name(finding.Severity)} | {MarkdownReport.Time(finding.LastVerifiedAt)} |");
            }

            Line();
            if (remaining.Count > remaining.First.Count)
            {
                Line($"{remaining.Count - remaining.First.Count} more are not listed.");
                Line();
            }
        }

        Line("## Links between repositories");
        Line();
        if (comparison.Links is not { } links)
        {
            Line("One of the audits ended before it had read the links. They are not compared.");
            return text.ToString();
        }

        Line($"{links.Added.Count} added, {links.Removed.Count} removed, {links.Changed.Count} changed, {links.Same} the same, {links.NotCompared} not compared.");
        Line();
        if (links.Added.Count + links.Removed.Count + links.Changed.Count > 0)
        {
            Line("| Change | Consumer | Provider | Contract | Versions |");
            Line("|---|---|---|---|---|");
            Rows("added", links.Added);
            Rows("removed", links.Removed);
            Rows("before", links.Changed.Select(static item => item.Before));
            Rows("after", links.Changed.Select(static item => item.After));
        }

        return text.ToString();

        void Line(string line = "") => text.Append(line).Append('\n');

        void Left(string title, IReadOnlyList<RepositoryId> repositories)
        {
            if (repositories.Count > 0)
            {
                Line($"{title}: {string.Join(", ", repositories.Select(static id => Escape(id.Value)))}.");
                Line();
            }
        }

        void Rows(string change, IEnumerable<LinkView> rows)
        {
            foreach (var link in rows)
            {
                Line($"| {change} | {Side(link.Consumer)} | {Side(link.Provider)} | {Escape(link.Contract)} | {Escape($"{link.ConsumerVersion ?? "?"} / {link.ProviderVersion ?? "?"}, {MarkdownReport.Name(link.Strength)}")} |");
            }
        }

        static string Escape(string value) => MarkdownReport.Escape(value);
        static string Side(RepositoryId? id) => id is { } known ? Escape(known.Value) : "unknown";
        static string Commit(CommitSha? commit) => commit is { } known ? $"`{known.Value}`" : "not read";
        static string Share(UnitCounts units) => $"{units.Checked + units.Reused} of {units.Planned + units.Checked + units.Reused + units.Deferred + units.Failed}";
    }
}
