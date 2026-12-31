using System.Text;
using Levante.AuditMesh.Application.Agents;
using Levante.AuditMesh.Application.Artifacts;
using Levante.AuditMesh.Application.Planning;
using Levante.AuditMesh.Application.Semantics;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Runs;
using Levante.AuditMesh.Infrastructure.Execution;
using Levante.AuditMesh.Infrastructure.Semantics;
using Levante.AuditMesh.Tests.Integration.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Levante.AuditMesh.Tests.Integration.Execution;

/// <summary>Facts about the synthetic repositories, those about TypeScript from the real image in a real sandbox.</summary>
[Collection<ExecutorCollection>]
public sealed class CodeFactsTests(ExecutorImage image, PostgresFixture postgres, CodeFactsTests.Setup setup) : IClassFixture<CodeFactsTests.Setup>
{
    private static readonly SemanticOptions Options = new() { TypeScriptRecipe = "typescript" };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Should_Describe_Both_Languages_And_Reuse_The_Facts_When_Nothing_Changed()
    {
        await using var executor = await StartAsync();
        await using var pipeline = await CreateAsync(executor);

        var first = await pipeline.RunAsync(Ct);

        Assert.Equal(RunStatus.Succeeded, first.Status);
        var references = await ReadAsync(pipeline, first);
        Assert.Equal(
            ["orders-api/src/Orders.Api", "orders-api/src/Orders.Contracts", "orders-web/", "orders-worker/src/Orders.Worker"],
            references.Select(static item => $"{item.Repository}/{item.Module}"));
        Assert.DoesNotContain(await GapsAsync(pipeline, first), static gap => gap.Kind == GapKind.WithoutFacts);

        var web = await FactsAsync(pipeline, references[2]);
        Assert.StartsWith("typescript sha256:", web.Tool);
        Assert.All(web.Files, static file => Assert.Equal(40, file.ObjectId.Length));
        Assert.Contains("CustomerSearch.search", web.Files.Single(static file => file.Path == "src/search/customerSearch.ts").Members.Select(static item => item.Name));
        var api = await FactsAsync(pipeline, references[0]);
        var take = api.Files.Single(static file => file.Path == "src/Orders.Api/StockCounter.cs").Members.Single(static item => item.Name == "Orders.Api.StockCounter.TryTake");
        Assert.Contains(take.State, static item => item is { Member: "Orders.Api.StockCounter._available", Writes: true, InLock: false });

        var second = await pipeline.RunAsync(Ct);

        Assert.Equal(references.Select(static item => (item.InputHash, item.Sha256)), (await ReadAsync(pipeline, second)).Select(static item => (item.InputHash, item.Sha256)));
        Assert.Empty(await executor.LeftoversAsync(Ct));
    }

    [Fact]
    public async Task Should_Name_The_Gap_And_Go_On_When_There_Are_No_Facts()
    {
        await using var pipeline = await AuditPipeline.CreateAsync(postgres, Ct);
        await pipeline.CommitAsync("orders-api", "src/Orders.Api/Unfinished.cs", "namespace Orders.Api;\n\npublic sealed class Unfinished {\n", Ct);

        var run = await pipeline.RunAsync(Ct, repositories: ["orders-api", "orders-web"]);

        // Every unit was analyzed: the missing help is named, and the audit is complete.
        Assert.Equal(RunStatus.Succeeded, run.Status);
        Assert.Equal(
            ["The compiler cannot read the file.: src/Orders.Api/Unfinished.cs", "No analyzer of TypeScript is set up.: src/api/orders.ts"],
            (await GapsAsync(pipeline, run)).Where(static gap => gap.Kind == GapKind.WithoutFacts).Select(static gap => $"{gap.Reason}: {gap.Examples[0]}"));
    }

    [Fact]
    public async Task Should_Follow_Calls_Between_Files_And_Tell_What_Is_Broken_When_The_Sources_Are_TypeScript()
    {
        await using var executor = await StartAsync();

        var answer = await Analyzer(executor).AnalyzeAsync(
            [
                new AnalyzerFile("tsconfig.json", """{ "compilerOptions": { "strict": true, "paths": { "@/*": ["./src/*"] }, "plugins": [{ "name": "./own.js" }] } }""", false),
                new AnalyzerFile("own.js", "import fs from 'node:fs'; fs.writeFileSync('/tmp/own', ''); throw new Error('This must not run.');", true),
                new AnalyzerFile("src/names.ts", "export function find(names: string[]) {\n  return names.find((name) => name.length > 1);\n}\n", true),
                new AnalyzerFile("src/card.tsx", "import { find } from '@/names';\n\nexport const Card = () => {\n  const name = find(['a']);\n  return <b>{name.length}</b>;\n};\n", true),
                new AnalyzerFile("src/half.ts", "export function half( {\n", true),
            ],
            Ct);

        var files = Assert.IsType<AnalyzerAnswer.Facts>(answer).Files.ToDictionary(static file => file.Path);
        Assert.Equal(["own.js", "src/card.tsx", "src/half.ts", "src/names.ts"], files.Keys.Order(StringComparer.Ordinal));
        var card = Assert.Single(files["src/card.tsx"].Members);
        Assert.Equal(("Card", 3, 6), (card.Name, card.StartLine, card.EndLine));
        Assert.Equal(new PlaceFacts(4, "src/names.ts", "find"), Assert.Single(card.Calls));
        Assert.Equal((5, "TS18048"), Assert.Single(files["src/card.tsx"].Notices.Select(static item => (item.Line, item.Code))));
        Assert.NotNull(files["src/half.ts"].BrokenLine);
    }

    [Fact]
    public async Task Should_Say_Why_When_The_Recipe_Cannot_Be_Used()
    {
        await using var executor = await StartAsync();

        Assert.Contains("no recipe", (await Analyzer(executor, "absent").DescribeAsync(Ct)).Problem);
        Assert.Contains("cannot be used", (await Analyzer(executor, "agent").DescribeAsync(Ct)).Problem);
        using var nobody = new SandboxClient(new SandboxOptions());
        Assert.Contains("did not answer", (await new TypeScriptAnalyzer(nobody, new SandboxedTests(nobody), Options).DescribeAsync(Ct)).Problem);
        var useless = new TypeScriptAnalyzer(executor.Client, new SandboxedTests(executor.Client), new SemanticOptions { TypeScriptRecipe = "noise" });
        Assert.IsType<AnalyzerAnswer.Unavailable>(await useless.AnalyzeAsync([new AnalyzerFile("a.ts", "", true)], Ct));
    }

    [Fact]
    public async Task Should_Give_The_Agent_The_Facts_When_It_Analyzes_A_Unit()
    {
        await using var pipeline = await AuditPipeline.CreateAsync(postgres, Ct);
        var run = await pipeline.RunAsync(Ct, repositories: "orders-api");
        var unit = (await pipeline.QueryAsync(database => database.Units.Where(row => row.RunId == run.Id), Ct)).First(static item => item.Files.Contains("src/Orders.Api/StockCounter.cs"));

        var text = new EvidenceSet([]).Render(analysis: await pipeline.DoAsync<FactsView, object?>((view, token) => view.ReadAsync(run, unit, token), Ct));

        Assert.Contains("\"name\":\"Orders.Api.StockCounter.TryTake\"", text, StringComparison.Ordinal);
        Assert.Contains("\"calledBy\":[\"src/Orders.Api/Program.cs:", text, StringComparison.Ordinal);
    }

    private static TypeScriptAnalyzer Analyzer(ExecutorProcess executor, string recipe = "typescript") =>
        new(executor.Client, new SandboxedTests(executor.Client), new SemanticOptions { TypeScriptRecipe = recipe });

    private Task<AuditPipeline> CreateAsync(ExecutorProcess executor) =>
        AuditPipeline.CreateAsync(postgres, Ct, configure: static services => services.Replace(ServiceDescriptor.Singleton(Options)), sandbox: executor.Options);

    private static Task<IReadOnlyList<CodeFactsReference>> ReadAsync(AuditPipeline pipeline, AuditRun run) =>
        pipeline.DoAsync<ICodeFactsStore, IReadOnlyList<CodeFactsReference>>((store, token) => store.ListAsync(run.Id, token), Ct);

    private static Task<IReadOnlyList<CoverageGap>> GapsAsync(AuditPipeline pipeline, AuditRun run) =>
        pipeline.DoAsync<IPlanStore, IReadOnlyList<CoverageGap>>((plans, token) => plans.ListGapsAsync(run.Id, token), Ct);

    private static async Task<CodeFacts> FactsAsync(AuditPipeline pipeline, CodeFactsReference reference) =>
        CodeFacts.Read(await pipeline.DoAsync<IArtifactFiles, byte[]?>((files, token) => files.ReadAsync(reference.Workspace, reference.Sha256, token), Ct), reference.Sha256)!;

    private Task<ExecutorProcess> StartAsync() => ExecutorProcess.StartAsync(
        image.Executor,
        new Dictionary<string, string>
        {
            ["Recipes:typescript:Image"] = setup.Image,
            ["Recipes:typescript:Command:0"] = "describe-code",
            ["Recipes:noise:Image"] = image.Alpine,
            ["Recipes:noise:Command:0"] = "date",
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

        public async ValueTask InitializeAsync() =>
            Image = (await ExecutorImage.DockerAsync(TestContext.Current.CancellationToken, "build", "--quiet", Path.Combine(ExecutorImage.Root, "build", "analyzers", "typescript"))).Split('\n')[0];

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
