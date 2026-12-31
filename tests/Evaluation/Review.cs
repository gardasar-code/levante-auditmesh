namespace Levante.AuditMesh.Evaluation;

public enum Judgement
{
    /// <summary>A real defect that has no label.</summary>
    Defect,
    NotDefect,

    /// <summary>The person could not decide. It counts as wrong.</summary>
    Undecided,
}

/// <summary>
/// Claims no label speaks about, for a person. It does not say which configuration made a claim, how often, or what the check
/// decided: this would steer the answer.
/// </summary>
/// <param name="Id">Hash of the claim, which also gives the order.</param>
/// <param name="Scenario">What to look at.</param>
/// <param name="Rule">Kind of the defect.</param>
/// <param name="Title">As the agent wrote it.</param>
/// <param name="RootCause">As the agent wrote it.</param>
/// <param name="Trigger">As the agent wrote it.</param>
/// <param name="Places">Checked places.</param>
/// <param name="Judgement">Null until a person decides.</param>
public sealed record ReviewItem(string Id, string Scenario, string Rule, string Title, string RootCause, string Trigger, IReadOnlyList<Place> Places, Judgement? Judgement)
{
    /// <param name="results">What was observed.</param>
    /// <param name="earlier">Decisions that are already made. They are kept.</param>
    public static IReadOnlyList<ReviewItem> Create(EvaluationResults results, IReadOnlyList<ReviewItem> earlier)
    {
        var decided = earlier.Where(static item => item.Judgement is not null).ToDictionary(static item => item.Id, static item => item.Judgement, StringComparer.Ordinal);
        return
        [
            .. from observation in results.Observations
               let scenario = results.Scenarios.Single(item => item.Name == observation.Scenario)
               from claim in observation.Candidates.Concat(observation.Findings)
               where claim.Status != Domain.Findings.CandidateStatus.Rejected && Scoring.Match(claim, scenario) is null
               group claim by (claim.Id, observation.Scenario) into same
               orderby same.Key.Id
               let first = same.First()
               select new ReviewItem(first.Id, same.Key.Scenario, first.Rule, first.Title, first.RootCause, first.Trigger, first.Places, decided.GetValueOrDefault(first.Id)),
        ];
    }
}
