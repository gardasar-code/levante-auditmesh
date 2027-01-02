using System.Text;
using System.Text.Json;
using Levante.AuditMesh.Application.Alerts;
using Levante.AuditMesh.Application.Artifacts;
using Levante.AuditMesh.Application.Graph;
using Levante.AuditMesh.Application.Planning;
using Levante.AuditMesh.Application.Runs;
using Levante.AuditMesh.Application.Security;
using Levante.AuditMesh.Application.Semantics;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Application.Sources;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Findings;
using Levante.AuditMesh.Domain.Graph;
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
/// <param name="Statement">What the agent said.</param>
/// <param name="Anchors">The places.</param>
/// <param name="SameCode">Only of a known finding that was refuted: whether its files are the same as when it was confirmed. Null: unknown.</param>
public sealed record CandidateDetails(CandidateStatement Statement, IReadOnlyList<EvidenceAnchor> Anchors, bool? SameCode = null);

/// <summary>Asks an agent about one unit. An answer without candidates is a complete result.</summary>
public sealed class AnalyzeHandler(
    ISourceStore sources, IRunStore runs, IPlanStore plans, ICandidateStore candidates, IArtifactFiles files, FactsView facts, AlertsView alerts, AgentRunner agents) : IStageHandler
{
    public RunStage Stage => RunStage.Analyze;

    public async Task<TaskOutcome> ExecuteAsync(ClaimedTask task, CancellationToken ct)
    {
        var run = task.Run;
        var settings = WorkspaceSettings.FromJson(run.Configuration);
        var unit = await plans.FindUnitAsync(run.Id, task.Task.Key, ct) ?? throw new InvalidOperationException("The unit is not planned.");
        var snapshots = (await runs.ListSnapshotsAsync(run.Id, ct)).Where(item => unit.Covers(item.Repository));
        EvidenceSet evidence;
        try
        {
            List<EvidenceDocument> documents = [];
            foreach (var snapshot in snapshots)
            {
                documents.AddRange(await EvidenceSet.ReadAsync(
                    sources, run.Workspace, settings.Repositories.First(item => item.Id == snapshot.Repository), snapshot,
                    unit.FilesOf(snapshot.Repository), ct));
            }

            evidence = new EvidenceSet(documents);
        }
        catch (SourceException exception)
        {
            return exception.Retryable
                ? new TaskOutcome.Retry(exception.Message, QueueProcessor.Backoff(task.Task))
                : new TaskOutcome.Blocked(exception.Message);
        }

        var profile = unit.Profile == AuditProfiles.Contracts ? ProfileCatalog.Contracts : ProfileCatalog.Find(unit.Profile, FileClassifier.LanguageOf(unit.Files[0])!.Value)!;
        var instructions = Instructions(profile, settings.Repositories.First(item => item.Id == unit.Repository).Profiles);
        var statement = await ReadStatementAsync(run, unit, ct);
        if (statement is not null && unit.RelatedRepository is null)
        {
            instructions = instructions.WithSources();
        }

        var agent = settings.AgentFor(profile.Id);
        var (analysis, opinions) = (await facts.ReadAsync(run, unit, ct), await alerts.ReadAsync(run, unit, ct));
        var (shown, question, fits) = agents.Fit<CandidateBatch>(agent, instructions, evidence, set => set.Render(statement, analysis, opinions));
        if (!fits)
        {
            // What the compiler says is a help, the code is the task.
            (shown, question, _) = agents.Fit<CandidateBatch>(agent, instructions, evidence, set => set.Render(statement, analysis: null, opinions));
        }

        evidence = shown;
        var (batch, failure) = await agents.AskAsync(
            task, settings, agent, instructions, question, CandidateBatch.CurrentVersion, profile.Version,
            json => AgentAnswer.ParseCandidates(json, profile.Id), ct);
        if (failure is TaskOutcome.Failed { OverBudget: true } tooExpensive)
        {
            // Not an attempt that failed: the next run begins with this unit.
            return new TaskOutcome.Completed(Commit: token => plans.SetUnitStatusAsync(run.Id, unit.Key, UnitStatus.Deferred, tooExpensive.Error, token));
        }

        if (failure is not null)
        {
            return failure;
        }

        List<Candidate> found = [.. batch!.Candidates.Select(statement => Check(unit, statement, evidence))];
        return new TaskOutcome.Completed(
            JsonSerializer.Serialize(
                new
                {
                    candidates = found.Count,
                    rejected = found.Count(static item => item.Status == CandidateStatus.Rejected),
                    considered = batch.Considered.Take(50).Select(static item => new
                    {
                        path = Redactor.Redact(item.Path),
                        symbol = Redactor.Redact(item.Symbol),
                        suspicion = Redactor.Redact(item.Suspicion),
                        result = Redactor.Redact(item.Result),
                    }),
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

    /// <summary>What the other enabled profiles look for is left to them: a defect that three profiles report becomes three findings.</summary>
    internal static AgentInstructions Instructions(ProfileDefinition profile, IReadOnlyList<string> enabled)
    {
        var others = ProfileCatalog.Besides(profile, enabled);
        return PromptCatalog.Compose(
            profile.Id,
            [
                ("Look especially at", profile.Focus),
                .. others.Count == 0
                    ? (ReadOnlySpan<(string, IReadOnlyList<string>)>)[]
                    : [("Other tasks look for the following in the same files. Do not report it, even if one of your rules would fit", others)],
                ("Allowed values of `rule`", RuleCatalog.For(profile.Id)),
                ("Order of the work", AgentAnswer.OrderOfWork),
                ("An answer is only accepted when", AgentAnswer.CandidateRequirements),
            ]);
    }

    /// <summary>
    /// What external sources say, and for a link its sides and what a program found in the descriptions of the contract. The verifier gets
    /// none of it: a defect has to be proven by the code alone.
    /// </summary>
    private async Task<object?> ReadStatementAsync(AuditRun run, AnalysisUnit unit, CancellationToken ct)
    {
        List<object> external = [];
        foreach (var call in (await plans.ListContextAsync(run.Id, ct)).Where(call => call.Units.Contains(unit.Key)))
        {
            var text = call.Sha256 is { } sha256 ? await files.ReadAsync(run.Workspace, sha256, ct) ?? throw new DamagedArtifactException() : null;
            external.Add(new
            {
                source = call.Server,
                call.Capability,
                call.ServerVersion,
                arguments = JsonSerializer.Deserialize<JsonElement>(call.Arguments),
                receivedAt = call.RequestedAt,
                text = text is null ? null : Encoding.UTF8.GetString(text),
                missing = text is null ? call.Reason : null,
            });
        }

        if (unit.RelatedRepository is not { } provider)
        {
            return external.Count == 0 ? null : new { external };
        }

        var comparisons = (await plans.ListEdgesAsync(run.Id, ct)).Where(edge => edge.IsCurrent && ContractPlanner.UnitKey(edge) == unit.Key)
            .SelectMany(static edge => edge.Comparisons.Where(static item => item.Result > Compatibility.Unchanged).Select(item => new { edge.Contract, comparison = item }))
            .OrderByDescending(static item => item.comparison.Result).Take(20)
            .Select(static item => item with { comparison = item.comparison with { Changes = [.. item.comparison.Changes.Take(10)], MoreChanges = item.comparison.MoreChanges + Math.Max(0, item.comparison.Changes.Count - 10) } });
        return new { consumer = unit.Repository, provider, comparisons, external };
    }

    /// <summary>One invented place is enough to throw the statement away. It is kept to measure the agent.</summary>
    private static Candidate Check(AnalysisUnit unit, CandidateStatement statement, EvidenceSet evidence)
    {
        var checks = statement.Evidence.Select(evidence.Check).ToList();
        var problem = checks.Select(static item => item.Problem).FirstOrDefault(static item => item is not null)
            ?? (unit.RelatedRepository is null || HasBothSides(statement.Evidence.Select(static item => item.Repository)) ? null : "Only one side of the contract is shown.");
        return new Candidate
        {
            Id = Guid.CreateVersion7(),
            RunId = unit.RunId,
            UnitKey = unit.Key,
            Rule = statement.Rule,
            Details = JsonSerializer.Serialize(
                new CandidateDetails(Clean(statement), [.. checks.Select(static item => item.Anchor).OfType<EvidenceAnchor>()]), AuditMeshJson.Options),
            Status = problem is null ? CandidateStatus.Pending : CandidateStatus.Rejected,
            Reason = problem,
        };
    }

    /// <summary>A contract is broken between two repositories. One side alone shows nothing.</summary>
    internal static bool HasBothSides(IEnumerable<RepositoryId> repositories) => repositories.Distinct().Skip(1).Any();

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
