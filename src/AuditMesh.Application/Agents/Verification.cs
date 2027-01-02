using System.Text.Json;
using Levante.AuditMesh.Application.Artifacts;
using Levante.AuditMesh.Application.Findings;
using Levante.AuditMesh.Application.Planning;
using Levante.AuditMesh.Application.Reproduction;
using Levante.AuditMesh.Application.Runs;
using Levante.AuditMesh.Application.Security;
using Levante.AuditMesh.Application.Semantics;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Application.Sources;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Findings;
using Levante.AuditMesh.Domain.Runs;

namespace Levante.AuditMesh.Application.Agents;

public enum Verdict
{
    Confirmed,
    Refuted,
    Inconclusive,
}

/// <summary>Answer to a check, version 1.</summary>
public sealed record VerificationAnswer
{
    public const int CurrentVersion = 1;

    public required int SchemaVersion { get; init; }

    /// <summary>Before the verdict: an answer is written from the beginning to the end, and the verdict has to follow from the reasons.</summary>
    public required string Reasoning { get; init; }

    public required Verdict Verdict { get; init; }

    /// <summary>Judged by the consequence, independently of the statement.</summary>
    public required Severity Severity { get; init; }

    public required Confidence Confidence { get; init; }

    /// <summary>Places that show the defect.</summary>
    public IReadOnlyList<EvidenceClaim> Evidence { get; init; } = [];

    /// <summary>Places that contradict it.</summary>
    public IReadOnlyList<EvidenceClaim> Contradictions { get; init; } = [];

    /// <summary>What would settle the question.</summary>
    public IReadOnlyList<string> Missing { get; init; } = [];

    public static VerificationAnswer Parse(string json)
    {
        var answer = AgentAnswer.Parse<VerificationAnswer>(json);
        AgentAnswer.Require(answer.SchemaVersion == CurrentVersion, "schemaVersion");
        AgentAnswer.Text(answer.Reasoning, "reasoning");
        AgentAnswer.Texts(answer.Missing, "missing", 20);
        foreach (var (claims, path) in ((IReadOnlyList<EvidenceClaim>, string)[])[(answer.Evidence, "evidence"), (answer.Contradictions, "contradictions")])
        {
            if (claims.Count > 0)
            {
                AgentAnswer.Claims(claims, path);
            }
        }

        return answer;
    }
}

/// <summary>Finds declarations in source text.</summary>
public interface ISymbolReader
{
    /// <returns>The full name when the symbol is declared at these lines, otherwise null.</returns>
    string? Find(string path, string text, string symbol, int startLine, int endLine);

    /// <returns>Lines of the declaration, or null when there is none.</returns>
    (int StartLine, int EndLine)? Locate(string path, string text, string symbol);
}

/// <summary>The task that looks at a known finding again.</summary>
public static class Recheck
{
    private const string Prefix = "finding/";

    public static string Key(Guid findingId) => Prefix + findingId;

    public static Guid? ParseKey(string key) => key.StartsWith(Prefix, StringComparison.Ordinal) ? Guid.Parse(key.AsSpan(Prefix.Length)) : null;
}

/// <summary>What is stored about a check. <paramref name="Test"/> is added later, when a test was tried.</summary>
public sealed record VerificationDetails(
    Verdict Verdict, string Reasoning, Severity Severity, Confidence Confidence, IReadOnlyList<EvidenceAnchor> Evidence, IReadOnlyList<EvidenceAnchor> Contradictions,
    IReadOnlyList<string> Missing, TestDetails? Test = null);

/// <summary>
/// The evidence of a defect as a file. It has no ids and dates, so the same evidence always has the same hash. Credentials are removed
/// from the excerpts, the hashes belong to the original lines.
/// </summary>
public sealed record EvidenceFile(int SchemaVersion, string Rule, IReadOnlyList<EvidenceFile.Place> Places)
{
    public const string MediaType = "application/vnd.auditmesh.evidence+json";

    /// <param name="Anchor">Where it is.</param>
    /// <param name="Role">Who named it.</param>
    /// <param name="Excerpt">The named lines.</param>
    /// <param name="Around">The same lines with those around them, for a person. Nobody has named the others. Null: an older file, or the lines are too long.</param>
    public sealed record Place(EvidenceAnchor Anchor, string Role, string Excerpt, Surroundings? Around = null);

    /// <param name="StartLine">Number of the first line.</param>
    /// <param name="Text">The lines.</param>
    public sealed record Surroundings(int StartLine, string Text);
}

/// <summary>
/// Checks one candidate. First the controller repeats the reading of every place from the snapshot. Then an agent gets the bare
/// statement in a new session. Its verdict counts only as far as its places are real: a verdict without them is inconclusive.
/// </summary>
public sealed class VerifyHandler(
    ISourceStore sources, IRunStore runs, IPlanStore plans, ICandidateStore candidates, IArtifactStore artifacts, ArtifactService storage, ISymbolReader symbols,
    IFindingStore findings, FactsView facts, AgentRunner agents, Reproducer reproducer) : IStageHandler
{
    /// <summary>Before and after the named lines: enough to see the method they belong to.</summary>
    private const int LinesAround = 12;

    /// <summary>Characters. More is a generated or a packed file, which nobody reads.</summary>
    private const int MaxAround = 16 * 1024;

    public RunStage Stage => RunStage.Verify;

    public async Task<TaskOutcome> ExecuteAsync(ClaimedTask task, CancellationToken ct)
    {
        var run = task.Run;
        if (Recheck.ParseKey(task.Task.Key) is { } known)
        {
            return await RecheckAsync(task, known, ct);
        }

        var reproduces = Reproducer.Handles(task.Task.Key);
        var candidate = await candidates.FindAsync(run.Id, reproduces ? Reproducer.CandidateOf(task.Task.Key) : Guid.Parse(task.Task.Key), ct) ?? throw new InvalidOperationException("The candidate does not exist.");
        var details = JsonSerializer.Deserialize<CandidateDetails>(candidate.Details, AuditMeshJson.Options)!;
        EvidenceSet evidence;
        try
        {
            evidence = await ReadAsync(run, candidate, details, ct);
        }
        catch (SourceException exception)
        {
            return exception.Retryable
                ? new TaskOutcome.Retry(exception.Message, QueueProcessor.Backoff(task.Task))
                : new TaskOutcome.Blocked(exception.Message);
        }

        if (reproduces)
        {
            return await reproducer.ExecuteAsync(task, candidate, details, evidence, ct);
        }

        List<EvidenceAnchor> anchors = [];
        foreach (var anchor in details.Anchors)
        {
            if (Repeat(anchor, evidence) is not { } repeated)
            {
                return Finish(candidate with { Status = CandidateStatus.Rejected, Reason = "A quoted place cannot be found again in the snapshot." });
            }

            anchors.Add(repeated);
        }

        return await AskAsync(task, candidate, details, anchors, evidence, ct);
    }

    private async Task<TaskOutcome> AskAsync(
        ClaimedTask task, Candidate candidate, CandidateDetails details, List<EvidenceAnchor> anchors, EvidenceSet evidence, CancellationToken ct)
    {
        var run = task.Run;
        details = details with { Anchors = anchors };
        var statement = details.Statement;
        var settings = WorkspaceSettings.FromJson(run.Configuration);
        var agent = settings.Agents.Verification ?? settings.DefaultAgent;
        var instructions = PromptCatalog.Compose(PromptCatalog.Verifier);
        // Without the arguments and the self-assessment of the author.
        (evidence, var question, _) = agents.Fit<VerificationAnswer>(agent, instructions, evidence, shown => shown.Render(
            new { statement.Rule, statement.Title, statement.Trigger, statement.Expected, statement.Observed, statement.Impact, places = anchors }));
        var (answer, failure) = await agents.AskAsync(
            task,
            settings,
            agent,
            instructions,
            question,
            VerificationAnswer.CurrentVersion,
            profileVersion: null,
            VerificationAnswer.Parse,
            ct);
        if (failure is not null)
        {
            return failure;
        }

        var verification = Judge(candidate.Rule, answer!, evidence);
        var file = new EvidenceFile(1, candidate.Rule,
        [
            .. Places(anchors, "statement", evidence), .. Places(verification.Evidence, "evidence", evidence), .. Places(verification.Contradictions, "contradiction", evidence),
        ]);
        var artifact = await storage.SaveAsync(
            run.Workspace,
            [.. file.Places.Select(static item => item.Anchor.Repository).Distinct().OrderBy(static id => id.Value, StringComparer.Ordinal)],
            EvidenceFile.MediaType,
            Sensitivity.Source,
            JsonSerializer.SerializeToUtf8Bytes(file, AuditMeshJson.Options),
            ct);
        if (candidate.FindingId is { } known && verification.Verdict == Verdict.Refuted)
        {
            details = details with { SameCode = await IsSameCodeAsync(run, known, [.. anchors, .. verification.Contradictions], ct) };
        }

        return Finish(
            candidate with
            {
                Details = JsonSerializer.Serialize(details, AuditMeshJson.Options),
                Status = Enum.Parse<CandidateStatus>(verification.Verdict.ToString()),
                Reason = verification.Reasoning,
                Verification = JsonSerializer.Serialize(verification, AuditMeshJson.Options),
                Artifact = artifact.Sha256,
            },
            artifact,
            verification.Verdict == Verdict.Confirmed ? Reproducer.Plan(run, candidate.Id, anchors) : []);
    }

    /// <summary>Looks at a known finding in the current source. It answers nothing when the source cannot be read.</summary>
    private async Task<TaskOutcome> RecheckAsync(ClaimedTask task, Guid findingId, CancellationToken ct)
    {
        var run = task.Run;
        var finding = await findings.FindAsync(run.Workspace, findingId, ct) ?? throw new InvalidOperationException("The finding does not exist.");
        var last = await findings.GetLastDetailsAsync(findingId, ct);
        var details = new CandidateDetails(last.Statement, last.Anchors);
        var candidate = new Candidate
        {
            Id = Guid.CreateVersion7(),
            RunId = run.Id,
            UnitKey = task.Task.Key,
            FindingId = findingId,
            Rule = finding.Rule,
            Details = JsonSerializer.Serialize(details, AuditMeshJson.Options),
        };
        EvidenceSet evidence;
        try
        {
            evidence = await ReadAsync(run, candidate, details, ct);
        }
        catch (SourceException exception)
        {
            return exception.Retryable
                ? new TaskOutcome.Retry(exception.Message, QueueProcessor.Backoff(task.Task))
                : new TaskOutcome.Blocked(exception.Message);
        }

        // The places have moved with the code. Those without a symbol stay only if the lines are the same.
        List<EvidenceAnchor> anchors = [];
        foreach (var anchor in last.Anchors)
        {
            if (Move(anchor, evidence) is { } moved)
            {
                anchors.Add(moved);
            }
        }

        return FindingIdentity.Main(anchors).Count == FindingIdentity.Main(last.Anchors).Count
            ? await AskAsync(task, candidate, details, anchors, evidence, ct)
            : Finish(candidate with { Status = CandidateStatus.Gone, Reason = "The quoted symbol does not exist in the file any more." });
    }

    /// <summary>
    /// Whole files and not the quoted lines: a repair often stands next to them. What contradicts the finding counts too, because a repair
    /// can be in another file.
    /// </summary>
    private async Task<bool?> IsSameCodeAsync(AuditRun run, Guid findingId, IReadOnlyList<EvidenceAnchor> places, CancellationToken ct)
    {
        var confirmed = await findings.GetConfirmedCommitsAsync(findingId, ct);
        var settings = WorkspaceSettings.FromJson(run.Configuration);
        foreach (var repository in places.GroupBy(static item => item.Repository))
        {
            var current = repository.First().Commit;
            if (!confirmed.TryGetValue(repository.Key, out var before))
            {
                return null;
            }

            if (before == current)
            {
                continue;
            }

            var source = settings.Repositories.First(item => item.Id == repository.Key);
            try
            {
                if (await sources.FindBaselineProblemAsync(run.Workspace, source, before, current, ct) is not null)
                {
                    return null;
                }

                if ((await sources.ListChangesAsync(run.Workspace, source, before, current, ct)).Intersect(repository.Select(static item => item.Path), StringComparer.Ordinal).Any())
                {
                    return false;
                }
            }
            catch (SourceException)
            {
                return null;
            }
        }

        return true;
    }

    private EvidenceAnchor? Move(EvidenceAnchor anchor, EvidenceSet evidence)
    {
        if (evidence.Documents.FirstOrDefault(item => item.Repository == anchor.Repository && item.Path == anchor.Path) is not { } document)
        {
            return null;
        }

        var length = anchor.EndLine - anchor.StartLine;
        for (var start = 1; start + length <= document.Lines.Count; start++)
        {
            if (document.Hash(start, start + length) == anchor.Sha256)
            {
                return anchor with { Commit = document.Commit, StartLine = start, EndLine = start + length };
            }
        }

        return anchor.Symbol is { } symbol && symbols.Locate(anchor.Path, document.Text, symbol) is { } lines
            ? anchor with { Commit = document.Commit, StartLine = lines.StartLine, EndLine = lines.EndLine, Sha256 = document.Hash(lines.StartLine, lines.EndLine) }
            : null;
    }

    /// <summary>Only a real place can confirm, and only a real place can refute. Doubt is never turned into an answer.</summary>
    private VerificationDetails Judge(string rule, VerificationAnswer answer, EvidenceSet evidence)
    {
        var shown = answer.Evidence.Select(claim => Locate(claim, evidence)).ToList();
        var contradicting = answer.Contradictions.Select(claim => Locate(claim, evidence)).ToList();
        var problem = shown.Contains(null) || contradicting.Contains(null) ? "The check quoted a place that does not exist."
            : answer.Verdict == Verdict.Confirmed && shown.Count == 0 ? "The check named no place that shows the defect."
            : answer.Verdict == Verdict.Confirmed && RuleCatalog.ProfileOf(rule) == AuditProfiles.Contracts
                && !AnalyzeHandler.HasBothSides(shown.Select(static item => item!.Repository)) ? "The check showed only one side of the contract."
            : answer.Verdict == Verdict.Refuted && contradicting.Count == 0 ? "The check named no place that contradicts the statement."
            : null;
        return new VerificationDetails(
            problem is null ? answer.Verdict : Verdict.Inconclusive,
            problem ?? Redactor.Redact(answer.Reasoning),
            answer.Severity,
            answer.Confidence,
            [.. shown.OfType<EvidenceAnchor>()],
            [.. contradicting.OfType<EvidenceAnchor>()],
            [.. answer.Missing.Select(Redactor.Redact)]);
    }

    private EvidenceAnchor? Locate(EvidenceClaim claim, EvidenceSet evidence) =>
        evidence.Check(claim).Anchor is { } anchor ? WithFullName(anchor, evidence) : null;

    /// <summary>The same place with the same hash in the text that was read again.</summary>
    private EvidenceAnchor? Repeat(EvidenceAnchor anchor, EvidenceSet evidence)
    {
        var again = Locate(
            new EvidenceClaim { Repository = anchor.Repository, Path = anchor.Path, Symbol = anchor.Symbol, StartLine = anchor.StartLine, EndLine = anchor.EndLine }, evidence);
        return again is not null && again.Commit == anchor.Commit && again.Sha256 == anchor.Sha256 ? again : null;
    }

    private EvidenceAnchor? WithFullName(EvidenceAnchor anchor, EvidenceSet evidence)
    {
        if (anchor.Symbol is not { } symbol)
        {
            return anchor;
        }

        var text = evidence.Documents.First(item => item.Repository == anchor.Repository && item.Path == anchor.Path).Text;
        return symbols.Find(anchor.Path, text, symbol, anchor.StartLine, anchor.EndLine) is { } name ? anchor with { Symbol = name } : null;
    }

    private static IEnumerable<EvidenceFile.Place> Places(IEnumerable<EvidenceAnchor> anchors, string role, EvidenceSet evidence) => anchors.Select(anchor =>
    {
        var document = evidence.Documents.First(item => item.Repository == anchor.Repository && item.Path == anchor.Path);
        var start = Math.Max(1, anchor.StartLine - LinesAround);
        var around = document.Excerpt(start, anchor.EndLine + LinesAround);
        return new EvidenceFile.Place(
            anchor, role, Redactor.Redact(document.Excerpt(anchor.StartLine, anchor.EndLine)), around.Length <= MaxAround ? new EvidenceFile.Surroundings(start, Redactor.Redact(around)) : null);
    });

    private TaskOutcome.Completed Finish(Candidate candidate, EvidenceArtifact? artifact = null, IReadOnlyList<NewTask>? next = null) => new(
        JsonSerializer.Serialize(new { status = candidate.Status }, AuditMeshJson.Options),
        next,
        Commit: async token =>
        {
            if (artifact is not null)
            {
                await artifacts.AddAsync(artifact, token);
            }

            await (candidate.FindingId is null ? candidates.UpdateAsync(candidate, token) : candidates.AddAsync([candidate], token));
        });

    /// <summary>
    /// The quoted files, the rest of the unit and what the compiler connects with the quoted places. A guard is often in another file: a value can
    /// have a type that no wrong one fits into, and a caller can have checked it.
    /// </summary>
    private async Task<EvidenceSet> ReadAsync(AuditRun run, Candidate candidate, CandidateDetails details, CancellationToken ct)
    {
        var settings = WorkspaceSettings.FromJson(run.Configuration);
        var unit = await plans.FindUnitAsync(run.Id, candidate.UnitKey, ct);
        List<EvidenceDocument> documents = [];
        foreach (var snapshot in await runs.ListSnapshotsAsync(run.Id, ct))
        {
            var paths = details.Anchors.Where(anchor => anchor.Repository == snapshot.Repository).Select(static anchor => anchor.Path)
                .Concat(unit?.FilesOf(snapshot.Repository) ?? []).ToHashSet();
            if (paths.Count > 0)
            {
                documents.AddRange(await EvidenceSet.ReadAsync(
                    sources, run.Workspace, settings.Repositories.First(item => item.Id == snapshot.Repository), snapshot, paths, ct,
                    await facts.FindRelatedAsync(run, snapshot.Repository, details.Anchors, ct)));
            }
        }

        return new EvidenceSet(documents);
    }
}
