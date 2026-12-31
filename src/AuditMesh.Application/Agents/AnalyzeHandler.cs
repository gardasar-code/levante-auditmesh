using System.Text.Json;
using Levante.AuditMesh.Application.Planning;
using Levante.AuditMesh.Application.Runs;
using Levante.AuditMesh.Application.Security;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Application.Sources;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Findings;
using Levante.AuditMesh.Domain.Runs;

namespace Levante.AuditMesh.Application.Agents;

public interface ICandidateStore
{
    Task AddAsync(IReadOnlyList<Candidate> candidates, CancellationToken ct);

    Task<Candidate?> FindAsync(Guid runId, Guid id, CancellationToken ct);

    Task UpdateAsync(Candidate candidate, CancellationToken ct);

    Task<IReadOnlyList<Candidate>> ListAsync(Guid runId, CancellationToken ct);
}

/// <summary>What is stored about a candidate: the statement without credentials and the places that were really found.</summary>
public sealed record CandidateDetails(CandidateStatement Statement, IReadOnlyList<EvidenceAnchor> Anchors);

/// <summary>Asks an agent about one unit. An answer without candidates is a complete result.</summary>
public sealed class AnalyzeHandler(ISourceStore sources, IRunStore runs, IPlanStore plans, ICandidateStore candidates, AgentRunner agents) : IStageHandler
{
    public RunStage Stage => RunStage.Analyze;

    public async Task<TaskOutcome> ExecuteAsync(ClaimedTask task, CancellationToken ct)
    {
        var run = task.Run;
        var settings = WorkspaceSettings.FromJson(run.Configuration);
        var unit = await plans.FindUnitAsync(run.Id, task.Task.Key, ct) ?? throw new InvalidOperationException("The unit is not planned.");
        var snapshot = (await runs.ListSnapshotsAsync(run.Id, ct)).First(item => item.Repository == unit.Repository);
        EvidenceSet evidence;
        try
        {
            evidence = new EvidenceSet(await EvidenceSet.ReadAsync(
                sources, run.Workspace, settings.Repositories.First(item => item.Id == unit.Repository), snapshot, unit.Files, ct));
        }
        catch (SourceException exception)
        {
            return exception.Retryable
                ? new TaskOutcome.Retry(exception.Message, QueueProcessor.Backoff(task.Task))
                : new TaskOutcome.Blocked(exception.Message);
        }

        var profile = ProfileCatalog.Find(unit.Profile, FileClassifier.LanguageOf(unit.Files[0])!.Value)!;
        var instructions = PromptCatalog.Compose(profile.Id, ("Look especially at", profile.Focus), ("Allowed values of `rule`", RuleCatalog.For(profile.Id)));
        var (batch, failure) = await agents.AskAsync(
            task, settings.Provider, instructions, evidence.Render(), CandidateBatch.CurrentVersion, profile.Version,
            json => AgentAnswer.ParseCandidates(json, profile.Id), ct);
        if (failure is not null)
        {
            return failure;
        }

        List<Candidate> found = [.. batch!.Candidates.Select(statement => Check(run.Id, unit.Key, statement, evidence))];
        return new TaskOutcome.Completed(
            JsonSerializer.Serialize(
                new
                {
                    candidates = found.Count,
                    rejected = found.Count(static item => item.Status == CandidateStatus.Rejected),
                    openQuestions = batch.OpenQuestions.Select(Redactor.Redact),
                    notInspected = batch.NotInspected.Select(static item => new { path = Redactor.Redact(item.Path), reason = Redactor.Redact(item.Reason) }),
                },
                AuditMeshJson.Options),
            [.. found.Where(static item => item.Status == CandidateStatus.Pending).Select(static item => new NewTask(RunStage.Verify, item.Id.ToString()))],
            Commit: async token =>
            {
                await candidates.AddAsync(found, token);
                await plans.SetUnitStatusAsync(run.Id, unit.Key, UnitStatus.Checked, null, token);
            });
    }

    /// <summary>One invented place is enough to throw the statement away. It is kept to measure the agent.</summary>
    private static Candidate Check(Guid runId, string unitKey, CandidateStatement statement, EvidenceSet evidence)
    {
        var checks = statement.Evidence.Select(evidence.Check).ToList();
        var problem = checks.Select(static item => item.Problem).FirstOrDefault(static item => item is not null);
        return new Candidate
        {
            Id = Guid.CreateVersion7(),
            RunId = runId,
            UnitKey = unitKey,
            Rule = statement.Rule,
            Details = JsonSerializer.Serialize(
                new CandidateDetails(Clean(statement), [.. checks.Select(static item => item.Anchor).OfType<EvidenceAnchor>()]), AuditMeshJson.Options),
            Status = problem is null ? CandidateStatus.Pending : CandidateStatus.Rejected,
            Reason = problem,
        };
    }

    private static CandidateStatement Clean(CandidateStatement statement) => statement with
    {
        Title = Redactor.Redact(statement.Title),
        RootCause = Redactor.Redact(statement.RootCause),
        Expected = Redactor.Redact(statement.Expected),
        Observed = Redactor.Redact(statement.Observed),
        Trigger = Redactor.Redact(statement.Trigger),
        Impact = Redactor.Redact(statement.Impact),
        Assumptions = [.. statement.Assumptions.Select(Redactor.Redact)],
        CounterEvidence = [.. statement.CounterEvidence.Select(Redactor.Redact)],
        RecommendedVerification = statement.RecommendedVerification is { } text ? Redactor.Redact(text) : null,
    };
}
