using System.Globalization;
using System.Text;
using Levante.AuditMesh.Domain.Findings;

namespace Levante.AuditMesh.Evaluation;

/// <summary>The scores for people. Every share is printed with its denominator.</summary>
public static class ScoreReport
{
    private const string None = "–";

    public static string Write(EvaluationResults results, IReadOnlyList<ConfigurationScore> scores)
    {
        var text = new StringBuilder();
        var defects = results.Scenarios.SelectMany(static item => item.Cases).DistinctBy(static item => item.Id).ToLookup(static item => item.IsDefect);
        text.Append("# Evaluation\n\n");
        Line($"AuditMesh {results.ProductVersion}, {results.StartedAt:yyyy-MM-dd HH:mm} UTC. {results.Scenarios.Count} scenarios, {results.Repetitions} repetitions, {defects[true].Count()} defects and {defects[false].Count()} counterexamples with labels.");
        Line($"Limits of every audit, the same for all configurations: {results.Limits.MaxUnits} units, {results.Limits.MaxCalls} calls, {results.Limits.MaxTokens} tokens.");
        text.Append("\nThe numbers are valid for these synthetic repositories only. They are no promise for other code.\n");
        if (results.Stopped is { } stopped)
        {
            Line($"\n**Not finished:** {stopped}");
        }

        foreach (var score in scores)
        {
            Write(score);
        }

        return text.ToString();

        void Write(ConfigurationScore score)
        {
            var verification = score.Configuration.Verification ?? score.Configuration.Discovery;
            Line($"\n## {score.Configuration.Name}\n");
            Line($"Discovery: {Name(score.Configuration.Discovery)}. Check: {Name(verification)}. Complete audits: {Format(new Share(score.Complete, score.Audits))}.\n");
            text.Append("| Target | State |\n|---|---|\n");
            Line($"| Precision of the report at least {Percent(Targets.MinPrecision)} | {State(score.Targets.Precision, score.Targets.WhyUnverified)} |");
            Line($"| Recall of the report at least {Percent(Targets.MinRecall)} | {State(score.Targets.Recall, score.Targets.WhyUnverified)} |\n");
            text.Append("| Measure | After the discovery | In the report |\n|---|---|---|\n");
            Row("Precision", static item => Format(item.Precision));
            Row("Precision per repetition", static item => Format(item.PrecisionSpread));
            Row("Precision, 95 % interval", static item => Format(item.PrecisionInterval));
            Row("Recall", static item => Format(item.Recall));
            Row("Recall per repetition", static item => Format(item.RecallSpread));
            Row("Recall, 95 % interval", static item => Format(item.RecallInterval));
            Row("F1 per repetition", static item => Format(item.F1));
            Row("F2 per repetition", static item => Format(item.F2));
            Row("Repeated claims", static item => Format(item.Duplicates));
            Row("Correct code reported", static item => Format(item.Counterexamples));
            Row("Claims without a label or a judgement", static item => item.Unjudged.ToString(CultureInfo.InvariantCulture));
            text.Append("\n| Profile | Defects | Precision of the report | Recall of the report |\n|---|---|---|---|\n");
            foreach (var profile in score.Profiles)
            {
                Line($"| {profile.Profile} | {profile.Cases} | {Format(profile.Precision)} | {Format(profile.Recall)} |");
            }

            text.Append("\n| Measure | Value |\n|---|---|\n");
            Line($"| Checked units | {Format(score.Coverage)} |");
            Line($"| Findings present in every repetition | {Format(score.Stable)} |");
            Line($"| Checks | {string.Join(", ", Enum.GetValues<CandidateStatus>().Where(score.Checks.ContainsKey).Select(status => $"{status}: {score.Checks[status]}"))} |");
            Line($"| Reported tokens | {score.Tokens?.ToString(CultureInfo.InvariantCulture) ?? "not reported"} |");
            Line($"| Tokens counted by the limits | {score.CountedTokens} |");
            Line($"| Reported tokens for a right finding | {Divide(score.Tokens, score.RightFindings)} |");
            Line($"| Seconds for a right finding | {Divide(score.Seconds, score.RightFindings)} |");
            Line($"| Defects never found | {(score.Missed.Count == 0 ? None : string.Join(", ", score.Missed))} |");
            Line($"\nViolations: {(score.Violations.Count == 0 ? "none." : string.Empty)}");
            foreach (var violation in score.Violations)
            {
                Line($"- {violation}");
            }

            void Row(string name, Func<StageScore, string> format) => Line($"| {name} | {format(score.Discovery)} | {format(score.Report)} |");
        }

        void Line(FormattableString line) => text.Append(line.ToString(CultureInfo.InvariantCulture)).Append('\n');
    }

    private static string Name(Application.Settings.AgentChoice agent) => agent.Model is { } model ? $"{agent.Provider} ({model})" : agent.Provider;

    private static string State(TargetState state, string? why) => state switch
    {
        TargetState.Met => "met on the synthetic repositories",
        TargetState.NotMet => "**not met**",
        _ => $"**unverified.** {why ?? "There were no claims."}",
    };

    private static string Percent(double value) => string.Create(CultureInfo.InvariantCulture, $"{value * 100:0.0} %");

    private static string Format(Share share) => string.Create(CultureInfo.InvariantCulture, $"{(share.Value is { } value ? Percent(value) : None)} ({share.Part}/{share.Whole})");

    private static string Format(Interval? interval) => interval is null ? None : $"{Percent(interval.Low)} to {Percent(interval.High)}";

    private static string Format(Spread spread) => spread is { Mean: { } mean, Min: { } min, Max: { } max }
        ? string.Create(CultureInfo.InvariantCulture, $"mean {Percent(mean)}, {Percent(min)} to {Percent(max)}, variance {spread.Variance?.ToString("0.0000", CultureInfo.InvariantCulture) ?? None}, n={spread.Count}")
        : None;

    private static string Divide(double? value, int count) => value is null || count == 0 ? None : (value.Value / count).ToString("0.0", CultureInfo.InvariantCulture);
}
