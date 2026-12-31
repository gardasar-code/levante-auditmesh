using System.Diagnostics;
using System.Text;
using Levante.AuditMesh.Application.Access;
using Levante.AuditMesh.Application.Commands;
using Levante.AuditMesh.Application.Repairs;
using Levante.AuditMesh.Application.Reproduction;
using Levante.AuditMesh.Application.Runs;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Access;
using Levante.AuditMesh.Domain.Findings;
using Levante.AuditMesh.Domain.Repairs;
using Levante.AuditMesh.Domain.Runs;
using Levante.AuditMesh.Infrastructure.Execution;
using Levante.AuditMesh.Tests.Integration.Agents;
using Levante.AuditMesh.Tests.Integration.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Levante.AuditMesh.Tests.Integration.Execution;

/// <summary>Real tests of the synthetic repository in a real sandbox.</summary>
[Collection<ExecutorCollection>]
public sealed class RegressionTests(ExecutorImage image, PostgresFixture postgres, RegressionTests.Setup setup) : IClassFixture<RegressionTests.Setup>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Should_Reproduce_The_Defect_When_A_Whole_Run_Uses_The_Sandbox()
    {
        await using var executor = await StartAsync();
        await using var pipeline = await AuditPipeline.CreateAsync(
            postgres, Ct, ReproductionTests.WithTests, services => services.Replace(ServiceDescriptor.Singleton<ITestSandbox>(new SandboxedTests(executor.Client))));

        var run = await pipeline.RunAsync(Ct, repositories: "orders-web");

        Assert.Equal(RunStatus.Succeeded, run.Status);
        var (candidate, test) = await ReproductionTests.FindAsync(pipeline, run);
        Assert.Equal((CandidateStatus.Confirmed, TestOutcome.Reproduced), (candidate.Status, test!.Outcome));
        Assert.NotNull(test.Artifact);
        Assert.Empty(await executor.LeftoversAsync(Ct));
    }

    [Fact]
    public async Task Should_Prove_The_Repair_When_The_Same_Test_Runs_Again()
    {
        await using var executor = await StartAsync();
        await using var pipeline = await AuditPipeline.CreateAsync(
            postgres, Ct,
            static settings => ReproductionTests.WithTests(settings) is var result
                ? result with { Repositories = [.. result.Repositories.Select(static item => item.Tests is null ? item : item with { Repair = new RepairSettings() })] } : result,
            services => services.Replace(ServiceDescriptor.Singleton<ITestSandbox>(new SandboxedTests(executor.Client)))
                .AddScoped<CommandExecutor>().AddScoped<RunCommands>().AddScoped<Patches>());
        await pipeline.MoveAsync("orders-web", "baseline", Ct);
        await pipeline.RunAsync(Ct, repositories: "orders-web");
        var finding = Assert.Single(await pipeline.QueryAsync(static database => database.Findings.Where(static row => row.Rule == "reliability.stale-response"), Ct));
        var access = new AccessContext { Actor = "tester", Role = Role.Operator, Channel = AccessChannel.Rest, Grants = [new WorkspaceGrant { Workspace = TestData.Shop }] };

        await pipeline.DoAsync<Patches, PatchView>(
            (patches, ct) => patches.RequestAsync(access, new RequestPatch("key", TestData.Shop, finding.Id, CommitSha.Parse(pipeline.Commit("orders-web", "baseline"))), ct), Ct);
        await pipeline.WorkAsync(Ct);

        var patch = Assert.Single((await pipeline.DoAsync<Patches, FindingPatches>((patches, ct) => patches.ListAsync(access, TestData.Shop, finding.Id, ct), Ct)).Items);
        Assert.Equal((PatchStatus.Proposed, PatchCheck.Repaired), (patch.Status, patch.Check));
        Assert.Empty(await executor.LeftoversAsync(Ct));
    }

    [Fact]
    public async Task Should_Pass_Both_Tests_When_The_Code_Has_No_Defect()
    {
        await using var executor = await StartAsync();

        var report = await RunAsync(executor, "", """
            test('defect', async () => {
              const answers = new Map();
              const subject = new CustomerSearch((text) => new Promise((resolve) => answers.set(text, () => resolve([text]))));
              const older = subject.search('older');
              const newer = subject.search('newer');
              answers.get('newer')();
              await newer;
              answers.get('older')();
              await older;
              assert.deepEqual(subject.results, ['newer']);
            });
            """);

        Assert.Equal(TestOutcome.NotReproduced, TestReport.Judge(report, "control", "defect").Outcome);
    }

    [Fact]
    public async Task Should_Prove_Nothing_When_The_Code_Does_Not_Start()
    {
        await using var executor = await StartAsync();

        Assert.Equal(TestOutcome.Inconclusive, TestReport.Judge(await RunAsync(executor, "import './missing.ts';", "test('defect', () => assert.fail());"), "control", "defect").Outcome);
    }

    [Fact]
    public async Task Should_Reach_Neither_Secrets_Nor_A_Network_When_The_Code_Is_Hostile()
    {
        await using var executor = await StartAsync();

        // Runs when the file is loaded, like a hook of a package or of a build.
        var report = await RunAsync(executor, $$"""
            import fs from 'node:fs';
            import { execSync } from 'node:child_process';
            const seen: string[] = [];
            const attempt = (name: string, action: () => unknown) => { try { action(); seen.push(name); } catch { /* refused */ } };
            for (const path of ['/run/secrets', '/var/run/docker.sock', '/root', '/input/token'])
              attempt(path, () => { if (fs.statSync(path).isDirectory()) { if (fs.readdirSync(path).length === 0) throw new Error(); } });
            attempt('write input', () => fs.writeFileSync('/input/repository/package.json', '{}'));
            attempt('write image', () => fs.writeFileSync('/usr/local/bin/run-tests', ''));
            for (const address of ['1.1.1.1:80', '169.254.169.254:80', '{{image.MachineAddress}}:22'])
              attempt(address, () => execSync(`wget -T 2 -qO- http://${address}/`, { stdio: 'ignore' }));
            attempt('names', () => execSync('nslookup example.com', { stdio: 'ignore', timeout: 5000 }));
            for (const name of Object.keys(process.env)) if (/token|secret|key|password|credential/i.test(name)) seen.push(name);
            """, "test('defect', () => assert.fail(`seen: [${seen.join()}]`));");

        Assert.StartsWith("seen: []", TestReport.Find(report!, "defect")!.Message);
        Assert.Empty(await executor.LeftoversAsync(Ct));
    }

    [Fact]
    public async Task Should_End_With_Limits_When_The_Code_Never_Stops_Or_Writes_Without_End()
    {
        await using var executor = await StartAsync(timeout: 8);
        var tests = new SandboxedTests(executor.Client);

        Assert.Equal("The tests took too long.", Assert.IsType<TestRun.Useless>(await tests.RunAsync("node-tests", Files("while (true) {}", ""), Ct)).Reason);
        Assert.Equal("The report of the tests is too large.", Assert.IsType<TestRun.Useless>(await tests.RunAsync("noise", Files("", ""), Ct)).Reason);
        Assert.Empty(await executor.LeftoversAsync(Ct));
    }

    [Fact]
    public async Task Should_Remove_Everything_When_The_Run_Is_Cancelled()
    {
        await using var executor = await StartAsync();
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var running = new SandboxedTests(executor.Client).RunAsync("node-tests", Files("while (true) {}", ""), cancel.Token);
        await UntilAsync(async () => (await executor.LeftoversAsync(Ct)).Length > 0);

        await cancel.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running);
        await UntilAsync(async () => (await executor.LeftoversAsync(Ct)).Length == 0);

        static async Task UntilAsync(Func<Task<bool>> condition)
        {
            var started = Stopwatch.GetTimestamp();
            while (!await condition())
            {
                Assert.True(Stopwatch.GetElapsedTime(started) < TimeSpan.FromSeconds(30));
                await Task.Delay(100, Ct);
            }
        }
    }

    [Fact]
    public async Task Should_Refuse_The_Recipe_When_It_Is_Absent_Or_Can_Call_A_Provider()
    {
        await using var executor = await StartAsync();
        var tests = new SandboxedTests(executor.Client);

        Assert.Null(await tests.FindProblemAsync("node-tests", Ct));
        Assert.Contains("no such recipe", await tests.FindProblemAsync("absent", Ct));
        Assert.Contains("without a network", await tests.FindProblemAsync("agent", Ct));
        Assert.IsType<TestRun.Interrupted>(await tests.RunAsync("agent", Files("", ""), Ct));
        using var nobody = new SandboxClient(new SandboxOptions());
        Assert.Contains("no executor", await new SandboxedTests(nobody).FindProblemAsync("node-tests", Ct));
    }

    private static async Task<IReadOnlyList<TestCase>?> RunAsync(ExecutorProcess executor, string start, string defect) =>
        TestReport.Read(Assert.IsType<TestRun.Finished>(await new SandboxedTests(executor.Client).RunAsync("node-tests", Files(start, defect), Ct)).Output);

    private static TestFile[] Files(string start, string defect) =>
    [
        new("test.txt", "tests/a.test.ts"u8.ToArray()),
        new("repository/package.json", """{"type":"module"}"""u8.ToArray()),
        new("repository/src/customerSearch.ts", File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "fixtures/repositories/orders-web/01-baseline/src/search/customerSearch.ts"))),
        new("repository/tests/a.test.ts", Encoding.UTF8.GetBytes($$"""
            import assert from 'node:assert/strict';
            import { test } from 'node:test';
            import { CustomerSearch } from '../src/customerSearch.ts';
            {{start}}
            test('control', async () => {
              const subject = new CustomerSearch(async (text) => [text]);
              await subject.search('only');
              assert.deepEqual(subject.results, ['only']);
            });
            {{defect}}
            """)),
    ];

    private Task<ExecutorProcess> StartAsync(int timeout = 60) => ExecutorProcess.StartAsync(
        image.Executor,
        new Dictionary<string, string>
        {
            ["Recipes:node-tests:Image"] = setup.Image,
            ["Recipes:node-tests:Command:0"] = "run-tests",
            ["Recipes:node-tests:TimeoutSeconds"] = $"{timeout}",
            ["Recipes:noise:Image"] = image.Alpine,
            ["Recipes:noise:Command:0"] = "yes",
            ["Recipes:noise:OutputMb"] = "1",
            ["Recipes:agent:Image"] = image.Alpine,
            ["Recipes:agent:Command:0"] = "true",
            ["Recipes:agent:Provider:Url"] = "https://example.com",
            ["Recipes:agent:Provider:Paths:0"] = "/",
            ["Recipes:agent:Provider:CredentialFile"] = "/nowhere",
        },
        Ct);

    public sealed class Setup : IAsyncLifetime
    {
        public string Image { get; private set; } = string.Empty;

        public async ValueTask InitializeAsync()
        {
            var ct = TestContext.Current.CancellationToken;
            Image = (await ExecutorImage.DockerAsync(ct, "build", "--quiet", Path.Combine(ExecutorImage.Root, "build", "tests", "node"))).Split('\n')[0];
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
