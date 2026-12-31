using System.Text;
using System.Text.Json;
using Levante.AuditMesh.Application.Agents;
using Levante.AuditMesh.Application.Artifacts;
using Levante.AuditMesh.Application.Runs;
using Levante.AuditMesh.Application.Security;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Application.Sources;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Findings;
using Levante.AuditMesh.Domain.Runs;

namespace Levante.AuditMesh.Application.Reproduction;

/// <summary>What a test said about a confirmed defect. Without it the defect is shown by the source only.</summary>
/// <param name="Outcome">Result.</param>
/// <param name="Reason">Our own words, never those of the test.</param>
/// <param name="Artifact">SHA-256 of the file with the test and its result. Null: no test ran.</param>
public sealed record TestDetails(TestOutcome Outcome, string Reason, string? Artifact = null);

/// <summary>The test and its result as a file. Credentials are removed from the texts, which have limits.</summary>
public sealed record TestEvidenceFile(
    int SchemaVersion, RepositoryId Repository, CommitSha Commit, string Recipe, string? Image, string Path, string Code, string ControlTest, string DefectTest,
    TestOutcome Outcome, string Reason, IReadOnlyList<TestCase> Results)
{
    public const string MediaType = "application/vnd.auditmesh.test+json";
}

/// <summary>
/// Tries to show a confirmed defect with a test, when the operator has a recipe for the repository. An agent writes the test, the sandbox
/// runs it. The result is added to the check and never changes its verdict: a test that did not run or did not fail proves nothing.
/// </summary>
public sealed class Reproducer(ISourceStore sources, IRunStore runs, ICandidateStore candidates, IArtifactStore artifacts, ArtifactService storage, ITestSandbox sandbox, AgentRunner agents,
    TimeProvider time)
{
    /// <summary>Files of one test run. The executor has its own limit.</summary>
    private const long MaxBytes = 48 * 1024 * 1024;

    private const int MaxFiles = 19_000;
    private const string WritePrefix = "write-test/";
    private const string RunPrefix = "run-test/";

    private static readonly TimeSpan BusyDelay = TimeSpan.FromMinutes(1);

    public static bool Handles(string key) => key.StartsWith(WritePrefix, StringComparison.Ordinal) || key.StartsWith(RunPrefix, StringComparison.Ordinal);

    public static Guid CandidateOf(string key) => Guid.Parse(key.AsSpan(key.IndexOf('/', StringComparison.Ordinal) + 1));

    /// <summary>The next task for a candidate that was just confirmed. Empty when no repository of it has a recipe.</summary>
    public static IReadOnlyList<NewTask> Plan(AuditRun run, Guid candidateId, IEnumerable<EvidenceAnchor> anchors) =>
        // Nobody has accepted the code of a proposal yet, so it is only read.
        run.Proposal is not null || FindRepository(run, anchors) is null ? [] : [new NewTask(RunStage.Verify, WritePrefix + candidateId)];

    public Task<TaskOutcome> ExecuteAsync(ClaimedTask task, Candidate candidate, CandidateDetails details, EvidenceSet evidence, CancellationToken ct) =>
        task.Task.Key.StartsWith(WritePrefix, StringComparison.Ordinal) ? WriteAsync(task, candidate, details, evidence, ct) : RunAsync(task, candidate, details, ct);

    private static RepositorySettings? FindRepository(AuditRun run, IEnumerable<EvidenceAnchor> anchors)
    {
        var settings = WorkspaceSettings.FromJson(run.Configuration);
        return anchors.Select(anchor => settings.Repositories.First(item => item.Id == anchor.Repository)).FirstOrDefault(static item => item.Tests is not null);
    }

    private async Task<TaskOutcome> WriteAsync(ClaimedTask task, Candidate candidate, CandidateDetails details, EvidenceSet evidence, CancellationToken ct)
    {
        var repository = FindRepository(task.Run, details.Anchors)!;
        var tests = repository.Tests!;
        // Asked first: a test that cannot run is not worth a call.
        if (await sandbox.FindProblemAsync(tests.Recipe, ct) is { } problem)
        {
            return Finish(candidate, new TestDetails(TestOutcome.Inconclusive, problem));
        }

        var statement = details.Statement;
        var settings = WorkspaceSettings.FromJson(task.Run.Configuration);
        var (proposal, failure) = await agents.AskAsync(
            task,
            settings,
            settings.DefaultAgent,
            PromptCatalog.Compose(PromptCatalog.RegressionTest),
            evidence.Render(new
            {
                statement.Rule,
                statement.Title,
                statement.Trigger,
                statement.Expected,
                statement.Observed,
                places = details.Anchors,
                test = new { repository = repository.Id, tests.Directory, tests.Framework },
            }),
            TestProposal.CurrentVersion,
            profileVersion: null,
            TestProposal.Parse,
            ct);
        return failure switch
        {
            null when proposal!.Feasible => new TaskOutcome.Completed(
                Next: [new NewTask(RunStage.Verify, RunPrefix + candidate.Id, JsonSerializer.Serialize(proposal, AuditMeshJson.Options))]),
            null => Finish(candidate, new TestDetails(TestOutcome.Inconclusive, "The agent sees no way to show it with a test.")),
            // The defect is confirmed already. The run is not incomplete because nobody wrote a test for it.
            TaskOutcome.Failed => Finish(candidate, new TestDetails(TestOutcome.Inconclusive, "The agent wrote no test.")),
            TaskOutcome.Retry when IsLastAttempt(task) => Finish(candidate, new TestDetails(TestOutcome.Inconclusive, "The agent wrote no test.")),
            _ => failure,
        };
    }

    private async Task<TaskOutcome> RunAsync(ClaimedTask task, Candidate candidate, CandidateDetails details, CancellationToken ct)
    {
        var proposal = JsonSerializer.Deserialize<TestProposal>(task.Task.Input, AuditMeshJson.Options)!;
        var repository = FindRepository(task.Run, details.Anchors)!;
        var tests = repository.Tests!;
        var snapshot = (await runs.ListSnapshotsAsync(task.Run.Id, ct)).First(item => item.Repository == repository.Id);
        var path = $"{tests.Directory}/{proposal.FileName}";
        TestRun result;
        try
        {
            var entries = await sources.ListAsync(task.Run.Workspace, repository, snapshot.Commit, ct);
            result = entries.Any(entry => entry.Path == path || entry.Path.StartsWith($"{path}/", StringComparison.Ordinal)) ? new TestRun.Useless("The repository already has a file with the name of the test.")
                : entries.Count > MaxFiles || entries.Sum(static entry => entry.Size) > MaxBytes ? new TestRun.Useless("The repository is too large for a test run.")
                : await sandbox.RunAsync(tests.Recipe, await ReadAsync(task.Run, repository, entries, path, proposal, ct), ct);
        }
        catch (SourceException exception)
        {
            result = exception.Retryable ? new TestRun.Interrupted(exception.Message) : new TestRun.Useless(exception.Message);
        }

        switch (result)
        {
            case TestRun.Busy:
                return new TaskOutcome.Deferred("All places for tests are taken.", time.GetUtcNow() + BusyDelay);
            case TestRun.Interrupted interrupted when !IsLastAttempt(task):
                return new TaskOutcome.Retry(interrupted.Reason, QueueProcessor.Backoff(task.Task));
        }

        var report = result is TestRun.Finished finished ? TestReport.Read(finished.Output) : null;
        var (outcome, reason) = result switch
        {
            TestRun.Useless useless => (TestOutcome.Inconclusive, useless.Reason),
            TestRun.Interrupted interrupted => (TestOutcome.Inconclusive, interrupted.Reason),
            _ => TestReport.Judge(report, proposal.ControlTest!, proposal.DefectTest!),
        };
        var file = new TestEvidenceFile(
            1,
            repository.Id,
            snapshot.Commit,
            tests.Recipe,
            (result as TestRun.Finished)?.Image ?? (result as TestRun.Useless)?.Image,
            path,
            Redactor.Redact(proposal.Code!),
            proposal.ControlTest!,
            proposal.DefectTest!,
            outcome,
            reason,
            // Only the two that count: a report can hold thousands.
            [.. ((string[])[proposal.ControlTest!, proposal.DefectTest!]).Select(name => TestReport.Find(report ?? [], name)).OfType<TestCase>().Select(static item => item with { Name = Redactor.Redact(item.Name) })]);
        var artifact = await storage.SaveAsync(
            task.Run.Workspace, [repository.Id], TestEvidenceFile.MediaType, Sensitivity.Source, JsonSerializer.SerializeToUtf8Bytes(file, AuditMeshJson.Options), ct);
        return Finish(candidate, new TestDetails(outcome, reason, artifact.Sha256), artifact);
    }

    /// <summary>The committed files as they are, and the test. Links and submodules are not followed.</summary>
    private async Task<IReadOnlyCollection<TestFile>> ReadAsync(
        AuditRun run, RepositorySettings repository, IReadOnlyList<SourceEntry> entries, string path, TestProposal proposal, CancellationToken ct)
    {
        List<TestFile> files = [new("test.txt", Encoding.UTF8.GetBytes(path)), new($"repository/{path}", Encoding.UTF8.GetBytes(proposal.Code!))];
        await foreach (var (entry, bytes) in sources.ReadAsync(run.Workspace, repository, [.. entries.Where(static entry => entry.Kind == SourceEntryKind.File)], ct))
        {
            files.Add(new($"repository/{entry.Path}", bytes));
        }

        return files;
    }

    private TaskOutcome.Completed Finish(Candidate candidate, TestDetails test, EvidenceArtifact? artifact = null)
    {
        var verification = JsonSerializer.Deserialize<VerificationDetails>(candidate.Verification!, AuditMeshJson.Options)! with { Test = test };
        return new TaskOutcome.Completed(
            JsonSerializer.Serialize(new { test = test.Outcome }, AuditMeshJson.Options),
            Commit: async token =>
            {
                if (artifact is not null)
                {
                    await artifacts.AddAsync(artifact, token);
                }

                await candidates.UpdateAsync(candidate with { Verification = JsonSerializer.Serialize(verification, AuditMeshJson.Options) }, token);
            });
    }

    private static bool IsLastAttempt(ClaimedTask task) => task.Task.Attempts >= task.Task.MaxAttempts;
}
