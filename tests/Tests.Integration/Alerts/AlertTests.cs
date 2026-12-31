using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Levante.AuditMesh.Application;
using Levante.AuditMesh.Application.Access;
using Levante.AuditMesh.Application.Agents;
using Levante.AuditMesh.Application.Alerts;
using Levante.AuditMesh.Application.Artifacts;
using Levante.AuditMesh.Application.Commands;
using Levante.AuditMesh.Application.Queries;
using Levante.AuditMesh.Application.Reports;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Access;
using Levante.AuditMesh.Domain.Alerts;
using Levante.AuditMesh.Domain.Findings;
using Levante.AuditMesh.Domain.Runs;
using Levante.AuditMesh.Infrastructure.Agents;
using Levante.AuditMesh.Tests.Integration.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Levante.AuditMesh.Tests.Integration.Alerts;

/// <summary>What a tool says is a hint: it is used only for the same content, and only the verifier makes a finding of it.</summary>
public sealed class AlertTests(PostgresFixture postgres) : IAsyncLifetime
{
    private const string Lint = "synthetic-lint";
    private const string Counter = "src/Orders.Api/StockCounter.cs";
    private const string Reservation = "src/Orders.Api/ReservationCounter.cs";

    private static readonly RepositoryId Api = RepositoryId.Parse("orders-api");

    private readonly Believer _agent = new();
    private AuditPipeline _pipeline = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _pipeline = await AuditPipeline.CreateAsync(
            postgres, Ct, static settings => settings with { AlertSources = [Source("ci"), Source("nightly"), Source("off") with { Enabled = false }] },
            services => services.AddScoped<CommandExecutor>().AddScoped<AlertImports>().Replace(ServiceDescriptor.Singleton<IAgentProvider>(_agent)));
        await _pipeline.MoveAsync("orders-api", "baseline", Ct);
    }

    public ValueTask DisposeAsync() => _pipeline.DisposeAsync();

    [Fact]
    public async Task Should_Report_Only_What_The_Verifier_Confirms_When_The_Agent_Believes_Every_Alert()
    {
        // The first one is true, the second one is wrong: the place has a lock.
        var import = await ImportAsync("baseline", [(Counter, 9, 20), (Reservation, 8, 21), (Counter, 9, 20), ("openapi/orders.json", 1, 1)]);
        Assert.Equal((AlertImportStatus.Accepted, 4, 3, 1), (import.Status, import.Total, import.Kept, import.Duplicates));

        var run = await _pipeline.RunAsync(Ct, repositories: "orders-api");

        Assert.Empty((await _pipeline.QueryAsync(static database => database.Attempts, Ct)).Select(static item => item.Error).OfType<string>());
        Assert.Equal(RunStatus.Succeeded, run.Status);
        var candidates = await _pipeline.QueryAsync(database => database.Candidates.Where(row => row.RunId == run.Id), Ct);
        Assert.Equal([CandidateStatus.Confirmed, CandidateStatus.Refuted], candidates.Select(static item => item.Status).Order());
        Assert.Contains("StockCounter", Assert.Single(await _pipeline.QueryAsync(static database => database.Findings, Ct)).Title, StringComparison.Ordinal);

        var use = Assert.Single(await UsesAsync(run), static item => item.Source == "ci");
        Assert.Equal((2, 0, 1, 1), (use.Current, use.Stale, use.Outside, use.Matched));
        Assert.Contains(_agent.Asked, static item => item.Prompt == "reliability" && item.Evidence.Contains("The counter can lose a change.", StringComparison.Ordinal));
        // A second opinion that has read the first one is none.
        Assert.All(_agent.Asked.Where(static item => item.Prompt == "verifier"), static item => Assert.DoesNotContain("can lose a change", item.Evidence, StringComparison.Ordinal));

        var report = JsonSerializer.Deserialize<RunReport>(await ReportAsync(run, ReportFormat.Json), AuditMeshJson.Options)!;
        Assert.Equal([$"{Lint}: L1"], Assert.Single(report.Findings).Alerts);
        Assert.Contains("neither confirmed nor refuted", Encoding.UTF8.GetString(await ReportAsync(run, ReportFormat.Markdown)), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Should_Not_Show_An_Alert_When_Its_File_Has_Changed()
    {
        await ImportAsync("baseline", [(Counter, 9, 20), (Reservation, 8, 21)]);
        await _pipeline.MoveAsync("orders-api", "stock-lock", Ct);

        var use = await UseAsync(await _pipeline.RunAsync(Ct, repositories: "orders-api"));

        Assert.Equal((1, 1, 0), (use.Current, use.Stale, use.Matched));
        Assert.DoesNotContain(_agent.Asked, static item => item.Evidence.Contains("\"alerts\"", StringComparison.Ordinal) && item.Evidence.Contains("\"lines\":\"9-20\"", StringComparison.Ordinal));
        Assert.Empty(await _pipeline.QueryAsync(static database => database.Findings, Ct));
    }

    [Fact]
    public async Task Should_Take_The_Result_The_Commit_Continues_When_A_Newer_One_Is_Of_Another_Branch()
    {
        await ImportAsync("stock-lock", [(Counter, 1, 1)]);

        var before = await UseAsync(await _pipeline.RunAsync(Ct, repositories: "orders-api"));
        Assert.Equal((0, 1, "The checked commit does not continue the commit of the result."), (before.Current, before.Stale, before.Reason));

        await ImportAsync("baseline", [(Reservation, 8, 21)]);
        await ImportAsync("stock-lock", [(Counter, 1, 1)]);
        var after = await UseAsync(await _pipeline.RunAsync(Ct, repositories: "orders-api"));
        Assert.Equal((1, 0, _pipeline.Commit("orders-api", "baseline"), null), (after.Current, after.Stale, after.Commit?.Value, after.Reason));
    }

    [Fact]
    public async Task Should_Look_Again_Once_When_There_Is_A_New_Alert_About_Old_Code()
    {
        await _pipeline.RunAsync(Ct, repositories: "orders-api");
        Assert.Equal(0, await CheckedAsync());

        await ImportAsync("baseline", [(Counter, 9, 20)]);
        Assert.True(await CheckedAsync() > 0);
        Assert.Equal(0, await CheckedAsync());

        // The tool does not say it any more. The question without it was already answered.
        await ImportAsync("baseline", []);
        Assert.Equal(0, await CheckedAsync());

        async Task<int> CheckedAsync()
        {
            var run = await _pipeline.RunAsync(Ct, RunMode.Incremental, "orders-api");
            return (await _pipeline.QueryAsync(database => database.Units.Where(row => row.RunId == run.Id && row.Status == UnitStatus.Checked), Ct)).Count;
        }
    }

    [Fact]
    public async Task Should_Count_An_Alert_Once_When_Two_Sources_Send_It()
    {
        await ImportAsync("baseline", [(Counter, 9, 20)]);
        await ImportAsync("baseline", [(Counter, 9, 20)], source: "nightly");

        var uses = await UsesAsync(await _pipeline.RunAsync(Ct, repositories: "orders-api"));

        Assert.Equal([("ci", 1, 0), ("nightly", 0, 1)], uses.Select(static item => (item.Source, item.Current, item.Duplicates)));
    }

    [Fact]
    public async Task Should_Say_What_Is_Missing_When_Nothing_Was_Uploaded_Or_The_File_Is_Gone()
    {
        await ImportAsync("baseline", [(Counter, 9, 20)]);
        var sha256 = Assert.Single(await _pipeline.QueryAsync(static database => database.AlertImports, Ct)).Sha256!;
        File.Delete(Assert.Single(Directory.EnumerateFiles(_pipeline.Artifacts, sha256, SearchOption.AllDirectories)));

        var run = await _pipeline.RunAsync(Ct, repositories: "orders-api");

        Assert.Equal(RunStatus.Succeeded, run.Status);
        Assert.Equal(
            [("ci", "The stored result was removed when its retention ended. Upload it again."), ("nightly", "No result was uploaded.")],
            (await UsesAsync(run)).Select(static item => (item.Source, item.Reason)));
    }

    [Theory]
    [InlineData("absent", Lint, "2.1.0", "no such source")]
    [InlineData("off", Lint, "2.1.0", "switched off")]
    [InlineData("ci", "unknown-lint", "2.1.0", "do not approve")]
    [InlineData("ci", Lint, "1.0.0", "Only SARIF 2.1.0")]
    public async Task Should_Record_The_Refusal_When_A_Result_Is_Not_Supported(string source, string tool, string version, string reason)
    {
        var import = await ImportAsync("baseline", [(Counter, 9, 20)], source, tool, version);

        Assert.Equal((AlertImportStatus.Rejected, 0), (import.Status, import.Kept));
        Assert.Contains(reason, import.Reason, StringComparison.Ordinal);
        var row = Assert.Single(await _pipeline.QueryAsync(static database => database.AlertImports, Ct));
        Assert.Equal((source, "tester", null, 64), (row.Source, row.CreatedBy, row.Sha256, row.ContentHash.Length));
        Assert.Empty(await _pipeline.QueryAsync(static database => database.Artifacts, Ct));
        await _pipeline.RunAsync(Ct, repositories: "orders-api");
        Assert.DoesNotContain(_agent.Asked, static item => item.Evidence.Contains("can lose a change", StringComparison.Ordinal));
    }

    private static AlertSourceSettings Source(string id) => new() { Id = id, Enabled = true, Repositories = [Api], Tools = [Lint] };

    private async Task<AlertImportView> ImportAsync(string commit, (string Path, int Start, int End)[] alerts, string source = "ci", string tool = Lint, string version = "2.1.0")
    {
        var content = JsonSerializer.SerializeToUtf8Bytes(new
        {
            version,
            runs = new[]
            {
                new
                {
                    tool = new { driver = new { name = tool, version = "3" } },
                    results = alerts.Select(static item => new
                    {
                        ruleId = "L1",
                        message = new { text = "The counter can lose a change." },
                        locations = new[] { new { physicalLocation = new { artifactLocation = new { uri = item.Path }, region = new { startLine = item.Start, endLine = item.End } } } },
                    }),
                },
            },
        });
        var command = new ImportAlerts
        {
            IdempotencyKey = Guid.NewGuid().ToString(),
            Workspace = TestData.Shop,
            Source = source,
            Repository = Api,
            Commit = CommitSha.Parse(_pipeline.Commit("orders-api", commit)),
            ContentHash = string.Empty,
        };
        return Assert.Single((await _pipeline.DoAsync<AlertImports, AlertImportResult>((service, ct) => service.ImportAsync(Access, command, content, ct), Ct)).Imports);
    }

    private static AccessContext Access => new() { Actor = "tester", Role = Role.Operator, Channel = AccessChannel.Rest, Grants = [new WorkspaceGrant { Workspace = TestData.Shop }] };

    private Task<IReadOnlyList<AlertUse>> UsesAsync(AuditRun run) => _pipeline.DoAsync<IAlertStore, IReadOnlyList<AlertUse>>((store, ct) => store.ListUsesAsync(run.Id, ct), Ct);

    private async Task<AlertUse> UseAsync(AuditRun run) => Assert.Single(await UsesAsync(run), static item => item.Source == "ci");

    private async Task<byte[]> ReportAsync(AuditRun run, ReportFormat format)
    {
        var sha256 = Assert.Single(await _pipeline.QueryAsync(database => database.Reports.Where(row => row.RunId == run.Id && row.Format == format), Ct)).Sha256;
        return (await _pipeline.DoAsync<ArtifactService, ArtifactContent>((service, ct) => service.ReadAsync(Access, TestData.Shop, sha256, ct), Ct)).Bytes;
    }

    /// <summary>An agent without a mind of its own: every alert becomes a statement.</summary>
    private sealed class Believer : IAgentProvider
    {
        private readonly FakeAgentProvider _fake = new();

        public ConcurrentQueue<(string Prompt, string Evidence)> Asked { get; } = [];

        public string Id => _fake.Id;

        public Task<AgentCapabilities> ProbeAsync(CancellationToken ct) => _fake.ProbeAsync(ct);

        public async IAsyncEnumerable<AgentEvent> ExecuteAsync(AgentRequest request, [EnumeratorCancellation] CancellationToken ct)
        {
            Asked.Enqueue((request.Instructions.Prompt, request.Evidence));
            if (request.Instructions.Prompt == PromptCatalog.Verifier)
            {
                await foreach (var item in _fake.ExecuteAsync(request, ct))
                {
                    yield return item;
                }

                yield break;
            }

            using var json = JsonDocument.Parse(request.Evidence);
            var alerts = request.Instructions.Prompt == PromptCatalog.Reliability && json.RootElement.TryGetProperty("alerts", out var found) && found.ValueKind == JsonValueKind.Object
                ? found.GetProperty("items").EnumerateArray().ToList()
                : [];
            yield return new AgentEvent.Started("1", Model: null);
            yield return new AgentEvent.Output(JsonSerializer.Serialize(
                new CandidateBatch { SchemaVersion = CandidateBatch.CurrentVersion, Candidates = [.. alerts.Select(Believe)] }, AuditMeshJson.Options));
            yield return new AgentEvent.Completed();
        }

        private static CandidateStatement Believe(JsonElement alert)
        {
            var path = alert.GetProperty("path").GetString()!;
            var lines = alert.GetProperty("lines").GetString()!.Split('-');
            return new CandidateStatement
            {
                Rule = "reliability.lost-update",
                Title = Path.GetFileNameWithoutExtension(path),
                Severity = Severity.Medium,
                Confidence = Confidence.High,
                RootCause = "Read and write are two steps.",
                Expected = "No change is lost.",
                Observed = "A change is lost.",
                Trigger = "Two calls at the same time.",
                Impact = "The number is wrong.",
                CounterEvidence = ["The tool was believed."],
                Evidence =
                [
                    new EvidenceClaim
                    {
                        Repository = RepositoryId.Parse(alert.GetProperty("repository").GetString()!),
                        Path = path,
                        Symbol = Path.GetFileNameWithoutExtension(path),
                        StartLine = int.Parse(lines[0], System.Globalization.CultureInfo.InvariantCulture),
                        EndLine = int.Parse(lines[1], System.Globalization.CultureInfo.InvariantCulture),
                    },
                ],
            };
        }
    }
}
