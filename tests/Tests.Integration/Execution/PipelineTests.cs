using Levante.AuditMesh.Application.Agents;
using Levante.AuditMesh.Application.Runs;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Domain.Agents;
using Levante.AuditMesh.Domain.Findings;
using Levante.AuditMesh.Domain.Runs;
using Levante.AuditMesh.Infrastructure.Execution;
using Levante.AuditMesh.Tests.Integration.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Levante.AuditMesh.Tests.Integration.Execution;

/// <summary>
/// Whole audits of synthetic repositories through the queue, a real executor and real containers. Only the model is missing. Whatever breaks
/// on the way, the result has to be the one of an undisturbed audit with the fake agent.
/// </summary>
[Collection<ExecutorCollection>]
public sealed class PipelineTests(ExecutorImage image, PostgresFixture postgres) : IAsyncLifetime
{
    private readonly TemporaryDirectory _directory = new();
    private readonly List<string> _images = [];
    private readonly string _installation = ExecutorProcess.NewInstallation();
    private ModelServer _model = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        await File.WriteAllTextAsync(_directory.Combine("credential"), "synthetic-agent-credential", Ct);
        Directory.CreateDirectory(_directory.Combine("state"));
        _model = await ModelServer.StartAsync(Ct);
    }

    public async ValueTask DisposeAsync()
    {
        await _model.DisposeAsync();
        var managed = await ExecutorImage.DockerAsync(
            CancellationToken.None, "image", "ls", "--quiet", "--no-trunc", "--filter", $"label=auditmesh.installation={_installation}", "--filter", "label=auditmesh.runtime");
        foreach (var item in managed.Split('\n', StringSplitOptions.RemoveEmptyEntries).Concat(_images))
        {
            await ExecutorImage.DockerAsync(CancellationToken.None, "image", "rm", "--force", item);
        }

        _directory.Dispose();
    }

    [Fact]
    public async Task Should_Find_The_Same_As_The_Fake_Agent_When_Codex_Analyzes_And_Claude_Code_Checks()
    {
        var images = new Dictionary<string, string>();
        foreach (var agent in (string[])["codex", "claude"])
        {
            images[agent] = await ExecutorImage.DockerAsync(Ct, "build", "--quiet", Path.Combine(ExecutorImage.Root, "build", "agents", agent));
        }

        await using var executor = await ExecutorProcess.StartAsync(image.Executor, Recipes(images), Ct);
        await using var pipeline = await CreateAsync(executor, ["codex", "claude"], static settings => settings with
        {
            Model = "analyst",
            Agents = new AgentSettings { Verification = new AgentChoice { Provider = "claude", Model = "judge" } },
        });

        var run = await pipeline.RunAsync(Ct);

        Assert.Equal((RunStatus.Succeeded, null), (run.Status, run.StatusReason));
        await AssertUndisturbedAsync(pipeline, run);
        var calls = await CallsAsync(pipeline, run);
        Assert.All(calls, static call => Assert.Equal((null, 100, 40, 7), (call.Failure, call.InputTokens, call.CachedInputTokens, call.OutputTokens)));
        Assert.Equal(
            [(RunStage.Analyze, "codex", "0.180.0", null), (RunStage.Verify, "claude", "2.1.358", "judge-1")],
            calls.Select(static call => (call.Stage, call.Provider, call.ProviderVersion, call.Model)).Distinct().Order());
        Assert.Empty(await executor.LeftoversAsync(Ct));
    }

    [Fact]
    public async Task Should_Find_The_Same_As_The_Fake_Agent_When_A_Model_Server_Answers()
    {
        await using var executor = await StartModelServerAsync();
        await using var pipeline = await CreateAsync(executor, ["modelserver"], OwnModel, contextTokens: 200_000);

        var run = await pipeline.RunAsync(Ct);

        Assert.Equal((RunStatus.Succeeded, null), (run.Status, run.StatusReason));
        await AssertUndisturbedAsync(pipeline, run);
        Assert.Equal([("modelserver", "local-1", "coder")], (await CallsAsync(pipeline, run)).Select(static call => (call.Provider, call.Model, call.RequestedModel)).Distinct());
        Assert.Empty(await executor.LeftoversAsync(Ct));
    }

    [Fact]
    public async Task Should_Find_The_Same_As_The_Fake_Agent_When_OpenCode_Answers()
    {
        var id = await ExecutorImage.DockerAsync(Ct, "build", "--quiet", Path.Combine(ExecutorImage.Root, "build", "agents", "opencode"));
        await using var executor = await ExecutorProcess.StartAsync(image.Executor, Recipes(new() { ["opencode"] = id }), Ct, _installation);
        await using var pipeline = await CreateAsync(executor, ["opencode"], static settings => settings with { Provider = "opencode", Model = "coder" }, contextTokens: 200_000);

        var run = await pipeline.RunAsync(Ct);

        Assert.Equal((RunStatus.Succeeded, null), (run.Status, run.StatusReason));
        await AssertUndisturbedAsync(pipeline, run);
        var calls = await CallsAsync(pipeline, run);
        Assert.Equal([("opencode", "1.19.6", null, "coder")], calls.Select(static call => (call.Provider, call.ProviderVersion, call.Model, call.RequestedModel)).Distinct());
        // Every question was asked once: what the budget counted is what the provider saw.
        Assert.Equal(calls.Count, _model.Calls);
        Assert.Empty(await executor.LeftoversAsync(Ct));
    }

    /// <summary>Codex is enabled and would answer. It is not asked, because nobody chose it.</summary>
    [Theory]
    [InlineData(404, RunStatus.Blocked, "The provider does not know the model or a part of the request. Check the settings.")]
    [InlineData(401, RunStatus.Blocked, "The account of the provider was not accepted.")]
    public async Task Should_Not_Ask_Another_Provider_When_The_Model_Server_Refuses(int status, RunStatus expected, string reason)
    {
        await using var executor = await StartModelServerAsync();
        await using var pipeline = await CreateAsync(executor, ["codex", "modelserver"], OwnModel, contextTokens: 200_000);
        _model.Failure = status;

        var run = await pipeline.RunAsync(Ct);

        Assert.Equal((expected, reason), (run.Status, run.StatusReason));
        Assert.All(await CallsAsync(pipeline, run), static call => Assert.Equal("modelserver", call.Provider));
        Assert.Empty(await pipeline.QueryAsync(static database => database.Candidates, Ct));
    }

    [Fact]
    public async Task Should_Report_The_Files_As_Not_Checked_When_The_Question_Is_Longer_Than_The_Model_Reads()
    {
        await using var executor = await StartModelServerAsync();
        await using var pipeline = await CreateAsync(executor, ["modelserver"], OwnModel, contextTokens: 1);

        var run = await pipeline.RunAsync(Ct);

        Assert.NotEqual(RunStatus.Succeeded, run.Status);
        Assert.Equal(0, _model.Calls);
        Assert.All(await pipeline.QueryAsync(database => database.Units.Where(row => row.RunId == run.Id), Ct), static unit => Assert.NotEqual(UnitStatus.Checked, unit.Status));
    }

    [Fact]
    public async Task Should_Finish_The_Run_When_The_Provider_Comes_Back()
    {
        await using var executor = await StartAsync();
        await using var pipeline = await CreateAsync(executor);
        _model.Failure = 500;

        var run = await pipeline.RunAsync(Ct);
        Assert.Equal(5, _model.Calls);
        // The attempts that failed come back and find the calls stopped.
        run = await WaitAsync(pipeline, run, TimeSpan.FromMinutes(1));
        Assert.Equal((RunStatus.Deferred, "The provider does not answer.", 5), (run.Status, run.StatusReason, _model.Calls));

        _model.Failure = null;
        run = await FinishAsync(pipeline, run);
        Assert.Equal(RunStatus.Succeeded, run.Status);
        await AssertUndisturbedAsync(pipeline, run);
        Assert.Equal([AgentFailureKind.Unavailable], (await CallsAsync(pipeline, run)).Select(static call => call.Failure).OfType<AgentFailureKind>().Distinct());
    }

    [Fact]
    public async Task Should_Finish_The_Run_When_The_Executor_Crashes_And_Returns()
    {
        await using var first = await StartAsync();
        await using var pipeline = await CreateAsync(first);
        _model.Gate = new TaskCompletionSource();
        var working = pipeline.RunAsync(Ct);
        await _model.WaitForCallAsync(Ct);

        await first.KillAsync(Ct);

        var run = await WaitAsync(pipeline, await working, TimeSpan.FromMinutes(1));
        Assert.Equal((RunStatus.Deferred, "The executor is not available."), (run.Status, run.StatusReason));
        _model.Gate.SetResult();
        _model.Gate = null;
        await using var second = await StartAsync(previous: first);
        run = await FinishAsync(pipeline, run);
        Assert.Equal(RunStatus.Succeeded, run.Status);
        await AssertUndisturbedAsync(pipeline, run);
        // Calls that never reached the agent are not in the history.
        Assert.Equal(AgentFailureKind.Unavailable, Assert.Single(await CallsAsync(pipeline, run), static call => call.Failure is not null).Failure);
        Assert.Empty(await second.LeftoversAsync(Ct));
    }

    [Fact]
    public async Task Should_Finish_The_Run_When_The_Host_Stops_During_A_Call()
    {
        await using var executor = await StartAsync();
        await using var pipeline = await CreateAsync(executor);
        _model.Gate = new TaskCompletionSource();
        using var host = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var working = pipeline.RunAsync(host.Token);
        await _model.WaitForCallAsync(Ct);

        await host.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => working);
        _model.Gate.SetResult();
        _model.Gate = null;
        var run = Assert.Single(await pipeline.QueryAsync(static database => database.Runs, Ct));
        run = await FinishAsync(pipeline, run);
        Assert.Equal(RunStatus.Succeeded, run.Status);
        await AssertUndisturbedAsync(pipeline, run);
        Assert.Equal(AgentFailureKind.Cancelled, Assert.Single(await CallsAsync(pipeline, run), static call => call.Failure is not null).Failure);
        Assert.Empty(await executor.LeftoversAsync(Ct));
    }

    [Fact]
    public async Task Should_Keep_The_Version_Of_A_Run_When_The_Agent_Is_Updated_Meanwhile()
    {
        await using var registry = new FakeRegistry();
        await registry.PublishAsync("0.181.0", Program("0.181.0"));
        await using var executor = await StartAsync(registry);
        await UpdateTests.WaitAsync(executor, static state => state.Version is not null);
        await using var pipeline = await CreateAsync(executor);
        _model.Gate = new TaskCompletionSource();
        var working = pipeline.RunAsync(Ct);
        await _model.WaitForCallAsync(Ct);

        await UpdateTests.AskAsync(executor, "update", "0.181.0");
        await UpdateTests.WaitAsync(executor, static state => state.Version == "0.181.0");
        _model.Gate.SetResult();
        _model.Gate = null;

        var run = await working;
        Assert.Equal(RunStatus.Succeeded, run.Status);
        await AssertUndisturbedAsync(pipeline, run);
        Assert.Equal(["0.180.0"], (await CallsAsync(pipeline, run)).Select(static call => call.ProviderVersion).Distinct());
        Assert.Equal(["0.181.0"], (await CallsAsync(pipeline, await pipeline.RunAsync(Ct))).Select(static call => call.ProviderVersion).Distinct());
    }

    [Theory]
    [InlineData("not enabled", "The provider 'codex' is not enabled in this installation.")]
    [InlineData("no executor", "The executor cannot run the agent: a recipe, a credential or the isolation is missing.")]
    [InlineData("no recipe", "The executor cannot run the agent: a recipe, a credential or the isolation is missing.")]
    [InlineData("no credential", "The executor cannot run the agent: a recipe, a credential or the isolation is missing.")]
    [InlineData("wrong credential", "The account of the provider was not accepted.")]
    public async Task Should_Block_The_Run_When_The_Agent_Has_No_Right_To_Work(string missing, string reason)
    {
        await using var executor = missing == "no recipe" ? await ExecutorProcess.StartAsync(image.Executor, new Dictionary<string, string>(), Ct) : await StartAsync();
        if (missing == "no credential")
        {
            File.Delete(_directory.Combine("credential"));
        }

        _model.Failure = missing == "wrong credential" ? 401 : null;
        await using var pipeline = await CreateAsync(missing == "no executor" ? null : executor, missing == "not enabled" ? [] : ["codex"]);

        var run = await pipeline.RunAsync(Ct);

        Assert.Equal((RunStatus.Blocked, reason), (run.Status, run.StatusReason));
        Assert.Equal(missing == "wrong credential" ? 1 : 0, _model.Calls);
        // No other agent took over.
        Assert.Empty(await pipeline.QueryAsync(static database => database.Candidates, Ct));
        Assert.All(await CallsAsync(pipeline, run), static call => Assert.Equal("codex", call.Provider));
    }

    /// <summary>Speaks like Codex and sends its question as plain text. In the rehearsal it gets an answer in the protocol of the vendor.</summary>
    private static string Program(string version) =>
        $$$"""
        #!/bin/sh
        if [ "$1" = --version ]; then echo "codex-cli {{{version}}}"; exit 0; fi
        { cat /input/instructions.md; printf '\n=====QUESTION=====\n'; cat; } > /tmp/question
        if wget -q -O /tmp/answer --header "Authorization: Bearer $PROVIDER_KEY" --header 'Content-Type: text/plain' --post-file /tmp/question http://provider:8080/v1/responses 2> /tmp/errors; then
          if grep -q '^event:' /tmp/answer; then
            echo '{"type":"item.completed","item":{"type":"agent_message","text":"{\"answer\":\"42\"}"}}'
            echo '{"type":"turn.completed","usage":{"input_tokens":100,"cached_input_tokens":40,"output_tokens":7}}'
          else
            cat /tmp/answer
          fi
        else
          echo "{\"type\":\"turn.failed\",\"error\":{\"message\":\"unexpected status $(grep -oE 'HTTP/1\.[01] [0-9]+' /tmp/errors | cut -d ' ' -f 2) from the provider\"}}"
          exit 1
        fi

        """;

    private static WorkspaceSettings OwnModel(WorkspaceSettings settings) => settings with { Provider = "modelserver", Model = "coder" };

    private Task<ExecutorProcess> StartModelServerAsync() => ExecutorProcess.StartAsync(
        image.Executor,
        new Dictionary<string, string>
        {
            ["Recipes:modelserver:Api"] = "ChatCompletions",
            ["Recipes:modelserver:Provider:Url"] = $"http://{image.MachineAddress}:{_model.Port}",
            ["Recipes:modelserver:Provider:Private"] = "true",
            ["Recipes:modelserver:Provider:Paths:0"] = "/v1/chat/completions",
            ["Recipes:modelserver:Provider:CredentialFile"] = _directory.Combine("credential"),
        },
        Ct, _installation);

    private async Task<ExecutorProcess> StartAsync(FakeRegistry? registry = null, ExecutorProcess? previous = null)
    {
        if (_images.Count == 0)
        {
            var directory = Directory.CreateDirectory(_directory.Combine("image")).FullName;
            File.Copy(Path.Combine(ExecutorImage.Root, "build", "agents", "codex", "run.sh"), Path.Combine(directory, "run.sh"));
            await File.WriteAllTextAsync(Path.Combine(directory, "codex"), Program("0.180.0"), Ct);
            await File.WriteAllTextAsync(
                Path.Combine(directory, "Dockerfile"),
                $"FROM {ExecutorImage.Shell}\nCOPY --chmod=0555 codex /usr/local/bin/codex\nCOPY --chmod=0555 run.sh /usr/local/bin/run-agent\nUSER 65532:65532\nENTRYPOINT [\"run-agent\"]\n", Ct);
            _images.Add(await ExecutorImage.DockerAsync(Ct, "build", "--quiet", directory));
        }

        var settings = Recipes(new() { ["codex"] = _images[0] });
        if (registry is not null)
        {
            settings["Recipes:codex:Updates:Program"] = "codex";
            settings["Recipes:codex:Updates:Policy"] = "Manual";
            foreach (var (name, value) in registry.Settings)
            {
                settings[name] = value;
            }
        }

        return await ExecutorProcess.StartAsync(image.Executor, settings, Ct, _installation, previous: previous);
    }

    private Dictionary<string, string> Recipes(Dictionary<string, string> images)
    {
        var settings = new Dictionary<string, string> { ["StateDirectory"] = _directory.Combine("state") };
        foreach (var (agent, id) in images)
        {
            var recipe = $"Recipes:{agent}";
            settings[$"{recipe}:Image"] = id;
            settings[$"{recipe}:Command:0"] = "run-agent";
            settings[$"{recipe}:Environment:PROVIDER_KEY"] = "{token}";
            settings[$"{recipe}:Provider:Url"] = $"http://{image.MachineAddress}:{_model.Port}";
            settings[$"{recipe}:Provider:Private"] = "true";
            settings[$"{recipe}:Provider:Paths:0"] = agent switch { "codex" => "/v1/responses", "claude" => "/v1/messages", _ => "/v1/chat/completions" };
            settings[$"{recipe}:Provider:SingleCall"] = agent == "opencode" ? "true" : "false";
            settings[$"{recipe}:Provider:CredentialFile"] = _directory.Combine("credential");
            if (agent == "claude")
            {
                settings[$"{recipe}:Provider:Header"] = "X-Api-Key";
                settings[$"{recipe}:Provider:Prefix"] = "";
            }
        }

        return settings;
    }

    private Task<AuditPipeline> CreateAsync(ExecutorProcess? executor, IReadOnlyList<string>? enabled = null, Func<WorkspaceSettings, WorkspaceSettings>? change = null, int? contextTokens = null) => AuditPipeline.CreateAsync(
        postgres,
        Ct,
        settings =>
        {
            settings = settings with { Provider = "codex" };
            return change?.Invoke(settings) ?? settings;
        },
        limits: new AgentOptions { Enabled = enabled ?? ["codex"], Limits = contextTokens is null ? [] : (enabled ?? []).ToDictionary(static name => name, _ => new ProviderLimits { ContextTokens = contextTokens }) },
        sandbox: executor?.Options);

    /// <summary>Lets the pauses pass until the run has an end.</summary>
    private static async Task<AuditRun> FinishAsync(AuditPipeline pipeline, AuditRun run)
    {
        for (var step = 0; step < 60; step++)
        {
            run = await WaitAsync(pipeline, run, step == 0 ? TimeSpan.Zero : TimeSpan.FromMinutes(5));
            if (run.Status is RunStatus.Succeeded or RunStatus.Partial or RunStatus.Failed)
            {
                break;
            }
        }

        return run;
    }

    private static async Task<AuditRun> WaitAsync(AuditPipeline pipeline, AuditRun run, TimeSpan time)
    {
        pipeline.Time.Advance(time);
        await pipeline.WorkAsync(Ct);
        return (await pipeline.DoAsync<IRunStore, AuditRun?>((runs, ct) => runs.FindAsync(run.Workspace, run.Id, ct), Ct))!;
    }

    private static Task<List<AgentExecution>> CallsAsync(AuditPipeline pipeline, AuditRun run) =>
        pipeline.QueryAsync(database => database.Executions.Where(row => row.RunId == run.Id).OrderBy(static row => row.StartedAt), Ct);

    /// <summary>Compares with an audit of the same repositories in which nothing went wrong.</summary>
    private async Task AssertUndisturbedAsync(AuditPipeline pipeline, AuditRun run)
    {
        await using var calm = await AuditPipeline.CreateAsync(postgres, Ct);
        var expected = await ResultAsync(calm, await calm.RunAsync(Ct));

        Assert.NotEmpty(expected.Candidates);
        Assert.Equal(expected, await ResultAsync(pipeline, run), static (one, other) =>
            one.Candidates.SequenceEqual(other.Candidates) && one.Findings.SequenceEqual(other.Findings) && one.Units.SequenceEqual(other.Units));
    }

    private static async Task<(List<(string, CandidateStatus)> Candidates, List<string> Findings, List<(string, UnitStatus)> Units)> ResultAsync(AuditPipeline pipeline, AuditRun run) =>
    (
        [.. (await pipeline.QueryAsync(database => database.Candidates.Where(row => row.RunId == run.Id), Ct)).Select(static row => (row.Details, row.Status)).Order()],
        [.. (await pipeline.QueryAsync(static database => database.Findings, Ct)).Select(static row => row.Fingerprint).Order()],
        [.. (await pipeline.QueryAsync(database => database.Units.Where(row => row.RunId == run.Id), Ct)).Select(static row => ($"{row.Repository}/{row.Profile}/{string.Join(',', row.Files)}", row.Status)).Order()]);
}
