using System.Text.Json;
using Levante.AuditMesh.Application.Access;
using Levante.AuditMesh.Application.Agents;
using Levante.AuditMesh.Application.Artifacts;
using Levante.AuditMesh.Application.Findings;
using Levante.AuditMesh.Application.Reproduction;
using Levante.AuditMesh.Application.Runs;
using Levante.AuditMesh.Application.Security;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Application.Sources;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Access;
using Levante.AuditMesh.Domain.Findings;
using Levante.AuditMesh.Domain.Repairs;
using Levante.AuditMesh.Domain.Runs;

namespace Levante.AuditMesh.Application.Repairs;

/// <summary>
/// Writes one patch and tests it (ADR-036). An agent proposes the edits, <see cref="PatchBuilder"/> decides whether they are a patch, and the
/// sandbox runs the test that showed the defect without the patch and with it. Nothing leaves the installation here.
/// </summary>
public sealed class RepairHandler(
    ISourceStore sources, IRunStore runs, IFindingStore findings, IPatchStore patches, IArtifactStore artifacts, ArtifactService storage, ITestSandbox sandbox, AgentRunner agents,
    TimeProvider time) : IStageHandler
{
    private const string TestKey = "test";

    private static readonly TimeSpan BusyDelay = TimeSpan.FromMinutes(1);

    public RunStage Stage => RunStage.Repair;

    public async Task<TaskOutcome> ExecuteAsync(ClaimedTask task, CancellationToken ct)
    {
        var patch = await patches.FindAsync(task.Run.Workspace, task.Run.Repair!.Value, ct) ?? throw new InvalidOperationException("The run belongs to no patch.");
        if (patch.Status != PatchStatus.Requested)
        {
            return new TaskOutcome.Completed();
        }

        var settings = WorkspaceSettings.FromJson(task.Run.Configuration);
        var repository = settings.Repositories.First(item => item.Id == patch.Repository);
        var finding = await findings.FindAsync(patch.Workspace, patch.FindingId, ct);
        if (finding?.Version != patch.FindingVersion)
        {
            return Finish(patch, PatchStatus.Outdated, "The finding has changed.");
        }

        if ((await runs.ListSnapshotsAsync(task.Run.Id, ct)).Single().Commit != patch.Commit)
        {
            // Said before anybody is paid.
            return Finish(patch, PatchStatus.Outdated, "The branch has another commit than the one the finding was seen in. Check the finding again first.");
        }

        var details = await findings.GetLastDetailsAsync(patch.FindingId, ct);
        try
        {
            return task.Task.Key == TestKey
                ? await TestAsync(task, patch, finding, details, repository, ct)
                : await WriteAsync(task, settings, patch, details, repository, ct);
        }
        catch (SourceException exception)
        {
            return exception.Retryable && !IsLastAttempt(task) ? new TaskOutcome.Retry(exception.Message, QueueProcessor.Backoff(task.Task)) : Finish(patch, PatchStatus.Failed, exception.Message);
        }
    }

    /// <summary>The files a repair may change, as they are in the commit.</summary>
    internal static async Task<IReadOnlyDictionary<string, (string Id, byte[] Bytes)>> ReadAsync(
        ISourceStore sources, Patch patch, RepositorySettings repository, IEnumerable<string> paths, CancellationToken ct)
    {
        var wanted = paths.ToHashSet(StringComparer.Ordinal);
        var entries = (await sources.ListAsync(patch.Workspace, repository, patch.Commit, ct)).Where(entry => entry.Kind == SourceEntryKind.File && wanted.Contains(entry.Path)).ToList();
        Dictionary<string, (string, byte[])> files = new(StringComparer.Ordinal);
        await foreach (var (entry, bytes) in sources.ReadAsync(patch.Workspace, repository, entries, ct))
        {
            files[entry.Path] = (entry.ObjectId, bytes);
        }

        return files;
    }

    private async Task<TaskOutcome> WriteAsync(
        ClaimedTask task, WorkspaceSettings settings, Patch patch, OccurrenceDetails details, RepositorySettings repository, CancellationToken ct)
    {
        List<string> paths = [.. details.Anchors.Select(static anchor => anchor.Path).Distinct()];
        var files = await ReadAsync(sources, patch, repository, paths, ct);
        if (files.Values.Sum(static file => (long)file.Bytes.Length) > settings.Limits.MaxUnitBytes)
        {
            return Finish(patch, PatchStatus.Failed, "The files of the finding are larger than the limit of the settings.");
        }

        var snapshot = (await runs.ListSnapshotsAsync(task.Run.Id, ct)).Single();
        var evidence = new EvidenceSet(await EvidenceSet.ReadAsync(sources, patch.Workspace, repository, snapshot, paths, ct));
        var statement = details.Statement;
        var instructions = PromptCatalog.Compose(PromptCatalog.Repair);
        var (_, question, _) = agents.Fit<RepairProposal>(settings.DefaultAgent, instructions, evidence, shown => shown.Render(
            new { statement.Rule, statement.Title, statement.RootCause, statement.Trigger, statement.Expected, statement.Observed, places = details.Anchors }));
        var (proposal, failure) = await agents.AskAsync(
            task,
            settings,
            settings.DefaultAgent,
            instructions,
            question,
            RepairProposal.CurrentVersion,
            profileVersion: null,
            json =>
            {
                var answer = RepairProposal.Parse(json);
                if (answer.Feasible)
                {
                    PatchBuilder.Build(answer.Edits, files, repository.Tests?.Directory);
                }

                return answer;
            },
            ct);
        return failure switch
        {
            null when proposal!.Feasible => new TaskOutcome.Completed(Next: [new NewTask(RunStage.Repair, TestKey, JsonSerializer.Serialize(proposal, AuditMeshJson.Options))]),
            null => Finish(patch, PatchStatus.Failed, "The agent sees no safe small repair."),
            TaskOutcome.Failed => Finish(patch, PatchStatus.Failed, "The agent wrote no acceptable repair."),
            TaskOutcome.Retry when IsLastAttempt(task) => Finish(patch, PatchStatus.Failed, "The agent wrote no acceptable repair."),
            _ => failure,
        };
    }

    private async Task<TaskOutcome> TestAsync(
        ClaimedTask task, Patch patch, Finding finding, OccurrenceDetails details, RepositorySettings repository, CancellationToken ct)
    {
        var proposal = JsonSerializer.Deserialize<RepairProposal>(task.Task.Input, AuditMeshJson.Options)!;
        var changes = PatchBuilder.Build(
            proposal.Edits, await ReadAsync(sources, patch, repository, proposal.Edits.Select(static edit => edit.Path), ct), repository.Tests?.Directory);
        var verdict = await CheckAsync(patch, details.Verification.Test, repository, changes, ct);
        switch (verdict.Interruption)
        {
            case TestRun.Busy:
                return new TaskOutcome.Deferred("All places for tests are taken.", time.GetUtcNow() + BusyDelay);
            case TestRun.Interrupted interrupted when !IsLastAttempt(task):
                return new TaskOutcome.Retry(interrupted.Reason, QueueProcessor.Backoff(task.Task));
        }

        var file = new PatchFile(
            1, patch.Id, finding.Id, finding.Rule, finding.Title, patch.Repository, patch.Commit, patch.Destination, Redactor.Redact(proposal.Reason), proposal.Edits,
            [.. changes.Select(static item => new PatchFile.Change(item.Path, item.BeforeId, item.AfterId))], string.Concat(changes.Select(static item => item.Diff)),
            verdict.Check, verdict.Reason, verdict.Test, verdict.Image);
        var artifact = await storage.SaveAsync(
            patch.Workspace, [patch.Repository], PatchFile.MediaType, Sensitivity.Source, JsonSerializer.SerializeToUtf8Bytes(file, AuditMeshJson.Options), ct);
        return Finish(patch with { Check = verdict.Check, ContentHash = artifact.Sha256 }, PatchStatus.Proposed, verdict.Reason, artifact);
    }

    /// <summary>
    /// The test was written before anybody thought about a repair. It is run without the patch too: a test that fails for another reason today
    /// says nothing about the patch.
    /// </summary>
    private async Task<Verdict> CheckAsync(
        Patch patch, TestDetails? known, RepositorySettings repository, IReadOnlyList<ChangedFile> changes, CancellationToken ct)
    {
        if (known is not { Outcome: TestOutcome.Reproduced, Artifact: { } sha256 } || repository.Tests is not { } settings)
        {
            return new Verdict(PatchCheck.NotTested, "No test has shown the defect, so nothing shows that it is repaired.");
        }

        TestEvidenceFile test;
        try
        {
            test = JsonSerializer.Deserialize<TestEvidenceFile>((await storage.ReadAsync(AccessTo(patch), patch.Workspace, sha256, ct)).Bytes, AuditMeshJson.Options)!;
        }
        catch (Exception exception) when (exception is ExpiredArtifactException or DamagedArtifactException or ObjectNotFoundException)
        {
            return new Verdict(PatchCheck.NotTested, "The file with the test does not exist any more.");
        }

        if (test.Repository != patch.Repository || test.Recipe != settings.Recipe || test.Code.Contains(Redactor.Mark, StringComparison.Ordinal))
        {
            return new Verdict(PatchCheck.NotTested, "The stored test cannot be repeated.");
        }

        if (await sandbox.FindProblemAsync(test.Recipe, ct) is { } unavailable)
        {
            return new Verdict(PatchCheck.NotTested, unavailable);
        }

        var (files, problem) = await TestInput.ReadAsync(sources, patch.Workspace, repository, patch.Commit, test.Path, test.Code, ct);
        if (problem is not null)
        {
            return new Verdict(PatchCheck.NotTested, problem);
        }

        var (before, image, interruption) = await RunAsync(files);
        if (interruption is not null || before != TestOutcome.Reproduced)
        {
            return new Verdict(PatchCheck.Inconclusive, (interruption as TestRun.Interrupted)?.Reason ?? "Without the patch the test does not fail as it did before.", sha256, image, interruption);
        }

        var changed = changes.ToDictionary(static item => TestInput.PathOf(item.Path), static item => item.Content);
        (var after, image, interruption) = await RunAsync([.. files.Select(file => changed.TryGetValue(file.Path, out var content) ? file with { Content = content } : file)]);
        return after switch
        {
            _ when interruption is not null => new Verdict(PatchCheck.Inconclusive, (interruption as TestRun.Interrupted)?.Reason ?? "The test was interrupted.", sha256, image, interruption),
            TestOutcome.NotReproduced => new Verdict(PatchCheck.Repaired, "The test of the defect fails without the patch and passes with it.", sha256, image),
            TestOutcome.Reproduced => new Verdict(PatchCheck.StillFails, "The test of the defect fails with the patch too.", sha256, image),
            _ => new Verdict(PatchCheck.Inconclusive, "With the patch the tests do not run as they did before.", sha256, image),
        };

        async Task<(TestOutcome Outcome, string? Image, TestRun? Interruption)> RunAsync(IReadOnlyCollection<TestFile> input) => await sandbox.RunAsync(test.Recipe, input, ct) switch
        {
            TestRun.Finished finished => (TestReport.Judge(TestReport.Read(finished.Output), test.ControlTest, test.DefectTest).Outcome, finished.Image, null),
            TestRun.Useless useless => (TestOutcome.Inconclusive, useless.Image, null),
            var stopped => (TestOutcome.Inconclusive, null, stopped),
        };
    }

    private TaskOutcome.Completed Finish(Patch patch, PatchStatus status, string reason, EvidenceArtifact? artifact = null) => new(
        JsonSerializer.Serialize(new { patch = status, patch.Check }, AuditMeshJson.Options),
        Commit: async token =>
        {
            if (artifact is not null)
            {
                await artifacts.AddAsync(artifact, token);
            }

            await patches.CompleteAsync(patch with { Status = status, Reason = reason }, token);
        });

    internal static AccessContext AccessTo(Patch patch) => new()
    {
        Actor = "repair",
        Role = Role.Viewer,
        Channel = AccessChannel.Internal,
        Grants = [new WorkspaceGrant { Workspace = patch.Workspace, Repositories = new HashSet<RepositoryId> { patch.Repository } }],
    };

    private static bool IsLastAttempt(ClaimedTask task) => task.Task.Attempts >= task.Task.MaxAttempts;

    private sealed record Verdict(PatchCheck Check, string Reason, string? Test = null, string? Image = null, TestRun? Interruption = null);
}
