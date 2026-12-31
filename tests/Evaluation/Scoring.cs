using Levante.AuditMesh.Application.Agents;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Findings;
using Levante.AuditMesh.Domain.Runs;

namespace Levante.AuditMesh.Evaluation;

/// <summary>A share together with what it was counted from. Without a denominator there is no value, not zero and not one.</summary>
public sealed record Share(int Part, int Whole)
{
    public double? Value => Whole == 0 ? null : (double)Part / Whole;

    public static Share Sum(IEnumerable<Share> items) => items.Aggregate(new Share(0, 0), static (sum, item) => new Share(sum.Part + item.Part, sum.Whole + item.Whole));
}

/// <summary>A number over the repetitions.</summary>
/// <param name="Mean">Null: not defined in any repetition.</param>
/// <param name="Min">The worst repetition.</param>
/// <param name="Max">The best repetition.</param>
/// <param name="Variance">Of the sample. Null with fewer than two repetitions.</param>
/// <param name="Count">Repetitions in which the number is defined.</param>
public sealed record Spread(double? Mean, double? Min, double? Max, double? Variance, int Count)
{
    public static Spread From(IEnumerable<double?> values)
    {
        var known = values.OfType<double>().ToList();
        if (known.Count == 0)
        {
            return new Spread(null, null, null, null, 0);
        }

        var mean = known.Average();
        return new Spread(mean, known.Min(), known.Max(), known.Count < 2 ? null : known.Sum(value => (value - mean) * (value - mean)) / (known.Count - 1), known.Count);
    }
}

/// <summary>95 % interval of Wilson. It speaks about the small number of cases, the spread speaks about the agent.</summary>
public sealed record Interval(double Low, double High)
{
    /// <param name="share">The observed share.</param>
    /// <param name="cases">Different cases. A repetition is not a new case.</param>
    public static Interval? Wilson(double? share, int cases)
    {
        if (share is not { } value || cases == 0)
        {
            return null;
        }

        const double Z = 1.959964;
        var scale = 1 + (Z * Z / cases);
        var center = (value + (Z * Z / (2 * cases))) / scale;
        var half = Z / scale * Math.Sqrt((value * (1 - value) / cases) + (Z * Z / (4.0 * cases * cases)));
        return new Interval(Math.Max(0, center - half), Math.Min(1, center + half));
    }
}

/// <summary>One stage of one configuration.</summary>
public sealed record StageScore
{
    /// <summary>Right claims of all claims without repeated ones, over all repetitions.</summary>
    public required Share Precision { get; init; }

    public required Spread PrecisionSpread { get; init; }

    public required Interval? PrecisionInterval { get; init; }

    /// <summary>Found defects of all labelled ones, over all repetitions.</summary>
    public required Share Recall { get; init; }

    public required Spread RecallSpread { get; init; }

    public required Interval? RecallInterval { get; init; }

    public required Spread F1 { get; init; }

    /// <summary>A missed defect weighs more than a wrong claim.</summary>
    public required Spread F2 { get; init; }

    /// <summary>Claims that repeat another one of the same audit.</summary>
    public required Share Duplicates { get; init; }

    /// <summary>Correct code that was reported.</summary>
    public required Share Counterexamples { get; init; }

    /// <summary>Claims without a label nobody has judged. They count as wrong.</summary>
    public required int Unjudged { get; init; }
}

public sealed record ProfileScore(string Profile, int Cases, Share Precision, Share Recall);

public enum TargetState
{
    /// <summary>There is no basis to say anything.</summary>
    Unverified,
    Met,
    NotMet,
}

public sealed record Targets(TargetState Precision, TargetState Recall, string? WhyUnverified)
{
    public const double MinPrecision = 0.8;
    public const double MinRecall = 0.7;
}

public sealed record ConfigurationScore
{
    public required Configuration Configuration { get; init; }

    public required int Audits { get; init; }

    /// <summary>Audits that ended with everything checked.</summary>
    public required int Complete { get; init; }

    public required StageScore Discovery { get; init; }

    public required StageScore Report { get; init; }

    /// <summary>Of the report.</summary>
    public required IReadOnlyList<ProfileScore> Profiles { get; init; }

    /// <summary>Defects never found in the report.</summary>
    public required IReadOnlyList<string> Missed { get; init; }

    public required IReadOnlyDictionary<CandidateStatus, int> Checks { get; init; }

    public required Share Coverage { get; init; }

    /// <summary>Findings that are in every repetition, of all findings. The identity includes the rule and the symbol.</summary>
    public required Share Stable { get; init; }

    /// <summary>Null when a call did not report its tokens.</summary>
    public required long? Tokens { get; init; }

    public required long CountedTokens { get; init; }

    public required double Seconds { get; init; }

    /// <summary>Right findings over all audits, repeated ones not counted.</summary>
    public required int RightFindings { get; init; }

    public required IReadOnlyList<string> Violations { get; init; }

    public required Targets Targets { get; init; }
}

public static class Scoring
{
    /// <summary>The rule is the same and every place of the case is quoted. The hidden label decides, not the words of the agent.</summary>
    /// <returns>Null: no label speaks about this claim.</returns>
    public static ExpectedCase? Match(Claim claim, Scenario scenario) => scenario.Cases
        .Where(item => item.Rule == claim.Rule && item.Places.All(place => claim.Places.Any(place.Overlaps)))
        .OrderByDescending(static item => item.IsDefect).FirstOrDefault();

    public static IReadOnlyList<ConfigurationScore> Score(EvaluationResults results, IReadOnlyList<ReviewItem> review)
    {
        var judgements = review.Where(static item => item.Judgement is not null).ToDictionary(static item => item.Id, static item => item.Judgement!.Value, StringComparer.Ordinal);
        var scenarios = results.Scenarios.ToDictionary(static item => item.Name, StringComparer.Ordinal);
        return [.. results.Configurations.Select(configuration =>
            Score(configuration, [.. results.Observations.Where(item => item.Configuration == configuration.Name)], results, scenarios, judgements))];
    }

    private static ConfigurationScore Score(
        Configuration configuration, IReadOnlyList<Observation> observations, EvaluationResults results, Dictionary<string, Scenario> scenarios, Dictionary<string, Judgement> judgements)
    {
        List<Tally> discovery = [.. observations.Select(item => Tally.Count(item.Repetition, scenarios[item.Scenario], item.Candidates, judgements))];
        List<Tally> report = [.. observations.Select(item => Tally.Count(item.Repetition, scenarios[item.Scenario], item.Findings, judgements))];
        var complete = observations.Count(static item => item.Status == RunStatus.Succeeded);
        var reportScore = Score(report);
        var repetitions = observations.Select(static item => item.Repetition).Distinct().Count();
        var stable = observations.SelectMany(static item => item.Findings.Select(finding => (item.Scenario, finding.Fingerprint, item.Repetition)))
            .Distinct().GroupBy(static item => (item.Scenario, item.Fingerprint)).Select(static group => group.Count()).ToList();
        return new ConfigurationScore
        {
            Configuration = configuration,
            Audits = observations.Count,
            Complete = complete,
            Discovery = Score(discovery),
            Report = reportScore,
            Profiles = [.. AuditProfiles.All.Select(profile => Score(profile, report))],
            Missed = [.. report.SelectMany(static item => item.Defects).Select(static item => item.Id).Except(report.SelectMany(static item => item.Found).Select(static item => item.Id)).Order(StringComparer.Ordinal)],
            Checks = observations.SelectMany(static item => item.Candidates).GroupBy(static item => item.Status).ToDictionary(static group => group.Key, static group => group.Count()),
            Coverage = Share.Sum(observations.Select(static item => new Share(
                item.Units.Checked + item.Units.Reused, item.Units.Checked + item.Units.Reused + item.Units.Planned + item.Units.Deferred + item.Units.Failed))),
            // One repetition cannot show whether the findings are stable.
            Stable = repetitions < 2 ? new Share(0, 0) : new Share(stable.Count(count => count == repetitions), stable.Count),
            Tokens = observations.Any(static item => item.Tokens is null) ? null : observations.Sum(static item => item.Tokens),
            CountedTokens = observations.Sum(static item => item.CountedTokens),
            Seconds = observations.Sum(static item => item.Seconds),
            RightFindings = report.Sum(static item => item.Right),
            Violations = [.. observations.SelectMany(static item => item.Violations.Select(text => $"{item.Scenario}, repetition {item.Repetition}: {text}"))],
            Targets = Check(configuration, observations.Count == results.Repetitions * results.Scenarios.Count && complete == observations.Count, results.Repetitions, reportScore),
        };
    }

    private static Targets Check(Configuration configuration, bool complete, int repetitions, StageScore score)
    {
        var why = !configuration.UsesModels ? "No model was used, so the numbers show only that the measurement works."
            : repetitions < EvaluationPlan.RepetitionsForTargets ? $"At least {EvaluationPlan.RepetitionsForTargets} repetitions are needed."
            : !complete ? "Not every audit was complete."
            : null;
        return new Targets(Compare(score.PrecisionSpread.Mean, Targets.MinPrecision), Compare(score.RecallSpread.Mean, Targets.MinRecall), why);

        TargetState Compare(double? value, double target) =>
            why is not null || value is null ? TargetState.Unverified : value >= target ? TargetState.Met : TargetState.NotMet;
    }

    private static StageScore Score(List<Tally> tallies)
    {
        var repetitions = tallies.GroupBy(static item => item.Repetition).Select(static group => (
            Precision: Share.Sum(group.Select(static item => item.Precision)), Recall: Share.Sum(group.Select(static item => item.Recall)))).ToList();
        var precision = Spread.From(repetitions.Select(static item => item.Precision.Value));
        var recall = Spread.From(repetitions.Select(static item => item.Recall.Value));
        return new StageScore
        {
            Precision = Share.Sum(repetitions.Select(static item => item.Precision)),
            PrecisionSpread = precision,
            PrecisionInterval = Interval.Wilson(precision.Mean, tallies.SelectMany(static item => item.Subjects).Distinct().Count()),
            Recall = Share.Sum(repetitions.Select(static item => item.Recall)),
            RecallSpread = recall,
            RecallInterval = Interval.Wilson(recall.Mean, tallies.SelectMany(static item => item.Defects).Select(static item => item.Id).Distinct().Count()),
            F1 = Spread.From(repetitions.Select(static item => Combine(item.Precision, item.Recall, 1))),
            F2 = Spread.From(repetitions.Select(static item => Combine(item.Precision, item.Recall, 2))),
            Duplicates = Share.Sum(tallies.Select(static item => new Share(item.Repeated, item.Claims))),
            Counterexamples = Share.Sum(tallies.Select(static item => item.Counterexamples)),
            Unjudged = tallies.Sum(static item => item.Unjudged),
        };
    }

    private static ProfileScore Score(string profile, List<Tally> tallies) => new(
        profile,
        tallies.SelectMany(static item => item.Defects).Where(item => RuleCatalog.ProfileOf(item.Rule) == profile).Select(static item => item.Id).Distinct().Count(),
        Share.Sum(tallies.Select(item => item.PrecisionOf(profile))),
        Share.Sum(tallies.Select(item => item.RecallOf(profile))));

    /// <summary>Without claims the precision is not defined, but with missed defects the result is still zero.</summary>
    private static double? Combine(Share precision, Share recall, int beta)
    {
        if (recall.Value is not { } found)
        {
            return null;
        }

        var right = precision.Value ?? 0;
        return right + found == 0 ? 0 : (1 + (beta * beta)) * right * found / ((beta * beta * right) + found);
    }

    /// <summary>The claims of one audit against the labels.</summary>
    private sealed record Tally(int Repetition, IReadOnlyList<ExpectedCase> Defects, IReadOnlyList<ExpectedCase> Found, IReadOnlyList<Counted> Counts, Share Counterexamples, int Claims)
    {
        public int Right => Counts.Count(static item => item.Right);

        public int Repeated => Claims - Counts.Count;

        public int Unjudged => Counts.Count(static item => item.Unjudged);

        public IEnumerable<string> Subjects => Counts.Select(static item => item.Subject);

        public Share Precision => new(Right, Counts.Count);

        public Share Recall => new(Found.Count, Defects.Count);

        public Share PrecisionOf(string profile)
        {
            var counts = Counts.Where(item => RuleCatalog.ProfileOf(item.Rule) == profile).ToList();
            return new Share(counts.Count(static item => item.Right), counts.Count);
        }

        public Share RecallOf(string profile) => new(
            Found.Count(item => RuleCatalog.ProfileOf(item.Rule) == profile), Defects.Count(item => RuleCatalog.ProfileOf(item.Rule) == profile));

        public static Tally Count(int repetition, Scenario scenario, IReadOnlyList<Claim> claims, Dictionary<string, Judgement> judgements)
        {
            Dictionary<string, Counted> counts = new(StringComparer.Ordinal);
            List<ExpectedCase> matched = [];
            foreach (var claim in claims)
            {
                // A place that does not exist makes the claim wrong, whatever it is about.
                var match = claim.Status == CandidateStatus.Rejected ? null : Match(claim, scenario);
                var judgement = match is null && judgements.TryGetValue(claim.Id, out var decided) ? decided : (Judgement?)null;
                if (match is not null)
                {
                    matched.Add(match);
                }

                var subject = match is null ? $"{claim.Rule} {string.Join(' ', claim.Places)}" : match.Id;
                counts.TryAdd(subject, new Counted(
                    subject, claim.Rule, match?.IsDefect ?? judgement == Judgement.Defect, match is null && judgement is null && claim.Status != CandidateStatus.Rejected));
            }

            return new Tally(
                repetition,
                [.. scenario.Cases.Where(static item => item.IsDefect)],
                [.. matched.Where(static item => item.IsDefect).Distinct()],
                [.. counts.Values],
                new Share(matched.Where(static item => !item.IsDefect).Distinct().Count(), scenario.Cases.Count(static item => !item.IsDefect)),
                claims.Count);
        }
    }

    private sealed record Counted(string Subject, string Rule, bool Right, bool Unjudged);
}
