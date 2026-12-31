using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using Levante.AuditMesh.Application;
using Levante.AuditMesh.Application.Agents;
using Levante.AuditMesh.Application.Artifacts;
using Levante.AuditMesh.Application.Context;
using Levante.AuditMesh.Application.Planning;
using Levante.AuditMesh.Application.Queries;
using Levante.AuditMesh.Application.Reports;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Findings;
using Levante.AuditMesh.Domain.Graph;
using Levante.AuditMesh.Domain.Runs;
using Levante.AuditMesh.Infrastructure.Agents;
using Levante.AuditMesh.Infrastructure.Context;
using Levante.AuditMesh.Tests.Integration.Persistence;
using Levante.AuditMesh.Tests.SchemaServer;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Levante.AuditMesh.Tests.Integration.Context;

/// <summary>A real MCP server of the official SDK on the loopback interface.</summary>
public sealed class ContextTests(PostgresFixture postgres) : IAsyncLifetime
{
    private const string Tool = "get_schema";
    private const string Resource = "schemas://contracts/{name}/notes";

    private readonly TemporaryDirectory _secrets = new();
    private readonly ConcurrentQueue<string?> _credentials = [];
    private readonly RecordingProvider _provider = new();
    private readonly List<IAsyncDisposable> _started = [];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => await File.WriteAllTextAsync(_secrets.Combine("schema-catalog"), "synthetic-outgoing\n", Ct);

    public async ValueTask DisposeAsync()
    {
        foreach (var item in Enumerable.Reverse(_started))
        {
            await item.DisposeAsync();
        }

        _secrets.Dispose();
    }

    [Fact]
    public async Task Should_Give_The_Agent_A_Versioned_Answer_When_The_Server_Is_Approved()
    {
        var url = await StartAsync();
        var server = await ApproveAsync(url);
        var pipeline = await PipelineAsync(server, url);

        var run = await pipeline.RunAsync(Ct, RunMode.CrossRepository);

        Assert.Equal((RunStatus.Succeeded, null), (run.Status, run.StatusReason));
        var calls = await CallsAsync(pipeline, run);
        Assert.All(calls, static call => Assert.Equal((ContextStatus.Received, "2.0.0"), (call.Status, call.ServerVersion)));
        Assert.Equal([Tool, Resource], calls.Select(static call => call.Capability).Distinct());
        Assert.Equal(server.Capabilities.Select(static item => item.Digest), calls.Select(static call => call.Digest).Distinct());
        var bytes = await pipeline.DoAsync<IArtifactFiles, byte[]?>((files, token) => files.ReadAsync(TestData.Shop, calls[0].Sha256!, token), Ct);
        Assert.Contains("\"version\":\"2.0.0\"", Encoding.UTF8.GetString(bytes!));

        // The answer is data for the analysis. The independent check works without it.
        var analysis = Assert.Single(_provider.Requests, static request => request.Instructions.Prompt == PromptCatalog.Contracts);
        Assert.Contains(SchemaServer.SchemaServer.Injection, analysis.Evidence);
        Assert.DoesNotContain(SchemaServer.SchemaServer.Injection, analysis.Instructions.Text);
        var checks = _provider.Requests.Where(static request => request.Instructions.Prompt == PromptCatalog.Verifier).ToList();
        Assert.NotEmpty(checks);
        Assert.All(checks, static request => Assert.DoesNotContain(SchemaServer.SchemaServer.Injection, request.Evidence));
        Assert.Single(await pipeline.QueryAsync(static database => database.Findings, Ct));

        // Only the credential of this server leaves the installation.
        Assert.All(_credentials, static value => Assert.Equal("Bearer synthetic-outgoing", value));
        var report = await ReportAsync(pipeline, run);
        Assert.Equal(calls.Count, report.Context.Count);
        Assert.Equal((calls.Count, 0), (report.Coverage.Context.Received, report.Coverage.Context.Missing));
    }

    [Theory]
    [InlineData(SchemaServerMode.Changed, ContextStatus.Denied, "The description has changed since it was approved.")]
    [InlineData(SchemaServerMode.Writable, ContextStatus.Denied, "The description has changed since it was approved.")]
    [InlineData(SchemaServerMode.Redirect, ContextStatus.Denied, "The server answered with a redirect.")]
    [InlineData(SchemaServerMode.Large, ContextStatus.Denied, "The answer is larger than 131072 bytes.")]
    [InlineData(SchemaServerMode.Endless, ContextStatus.Denied, "The answer of the server is too large.")]
    [InlineData(SchemaServerMode.Slow, ContextStatus.Unavailable, "The server did not answer in time.")]
    [InlineData(SchemaServerMode.Error, ContextStatus.Unavailable, "The tool reported an error.")]
    [InlineData(SchemaServerMode.Asks, ContextStatus.Denied, "The server asks for a person or a model. Nobody answers during an audit.")]
    [InlineData(SchemaServerMode.Unauthorized, ContextStatus.Unavailable, "The server did not accept the credential.")]
    public async Task Should_Report_A_Gap_When_The_Server_Misbehaves(SchemaServerMode mode, ContextStatus status, string reason)
    {
        var approved = await ApproveAsync(await StartAsync());
        var url = await StartAsync(mode);
        var pipeline = await PipelineAsync(approved with { Url = url, TimeoutSeconds = 2, Capabilities = [approved.Capabilities[0]] }, url);

        var run = await pipeline.RunAsync(Ct, RunMode.CrossRepository);

        var calls = await CallsAsync(pipeline, run);
        Assert.NotEmpty(calls);
        Assert.All(calls, call => Assert.Equal((status, reason, null), (call.Status, call.Reason, call.Sha256)));
        Assert.Equal(RunStatus.Partial, run.Status);
        Assert.Contains($"external sources without an answer: {calls.Count}", run.StatusReason);
        Assert.Equal(calls.Count, (await ReportAsync(pipeline, run)).Coverage.Context.Missing);

        // The audit itself goes on, and the agent knows what is missing.
        Assert.Single(await pipeline.QueryAsync(static database => database.Findings, Ct));
        Assert.Contains("\"missing\":\"The ", Assert.Single(_provider.Requests, static request => request.Instructions.Prompt == PromptCatalog.Contracts).Evidence);
    }

    [Fact]
    public async Task Should_Ask_Nothing_When_The_Server_Is_Not_Enabled()
    {
        var url = await StartAsync();
        var server = await ApproveAsync(url);
        _credentials.Clear();
        var pipeline = await PipelineAsync(server with { Enabled = false }, url);

        var run = await pipeline.RunAsync(Ct, RunMode.CrossRepository);

        Assert.Equal(RunStatus.Succeeded, run.Status);
        Assert.Empty(await CallsAsync(pipeline, run));
        Assert.Empty(_credentials);
    }

    /// <summary>The run was created with the approval. The operator took it back before the questions.</summary>
    [Theory]
    [InlineData("disabled")]
    [InlineData("capability")]
    [InlineData("address")]
    public async Task Should_Not_Ask_When_The_Approval_Was_Withdrawn(string change)
    {
        var url = await StartAsync();
        var server = await ApproveAsync(url);
        _credentials.Clear();
        var pipeline = await PipelineAsync(server, url);
        var withdrawn = change switch
        {
            "disabled" => server with { Enabled = false },
            "capability" => server with { Capabilities = [server.Capabilities[1]] },
            _ => server with { Url = "https://schemas.example.com/mcp" },
        };

        var run = await pipeline.RunAsync(RunMode.CrossRepository, [], settings => settings with { ContextServers = [withdrawn] }, Ct);

        var calls = await CallsAsync(pipeline, run);
        var denied = calls.Where(static call => call.Status == ContextStatus.Denied).ToList();
        Assert.NotEmpty(denied);
        Assert.All(denied, static call => Assert.Equal("The approval was withdrawn after the run was created.", call.Reason));
        Assert.Equal(change == "capability" ? [Resource] : [], calls.Except(denied).Select(static call => call.Capability).Distinct());
        Assert.Equal(change == "capability", !_credentials.IsEmpty);
        Assert.Equal(RunStatus.Partial, run.Status);
    }

    [Fact]
    public async Task Should_Skip_The_Rest_When_The_Limit_Of_Calls_Is_Reached()
    {
        var url = await StartAsync();
        var pipeline = await PipelineAsync(await ApproveAsync(url) with { MaxCallsPerRun = 1 }, url);

        var run = await pipeline.RunAsync(Ct, RunMode.CrossRepository);

        var calls = await CallsAsync(pipeline, run);
        Assert.Single(calls, static call => call.Status == ContextStatus.Received);
        Assert.All(calls.Where(static call => call.Status != ContextStatus.Received), static call => Assert.Equal((ContextStatus.Skipped, "The limit of 1 calls is reached."), (call.Status, call.Reason)));
        Assert.Equal(RunStatus.Partial, run.Status);
    }

    [Fact]
    public async Task Should_Refuse_Before_Any_Request_When_The_Address_Is_Not_Allowed()
    {
        var url = await StartAsync();
        var server = await ApproveAsync(url);
        _credentials.Clear();
        var port = new Uri(url).Port;

        Assert.Contains("not in the list", await DeniedAsync(new ContextOptions(), url));
        Assert.Contains("can use http", await DeniedAsync(new ContextOptions { AllowedHosts = [$"127.0.0.1:{port}"] }, url));
        // A public name that leads into the own network.
        Assert.Contains("address that is not allowed", await DeniedAsync(new ContextOptions { AllowedHosts = [$"localhost:{port}"] }, $"https://localhost:{port}/mcp"));
        Assert.Contains("address that is not allowed", await DeniedAsync(new ContextOptions { PrivateHosts = ["169.254.169.254"] }, "http://169.254.169.254/mcp"));
        Assert.Contains(
            "'schema-catalog' is not available", (await AskAsync(new ContextOptions { PrivateHosts = [$"127.0.0.1:{port}"] }, server)).Reason);
        Assert.Empty(_credentials);

        async Task<string?> DeniedAsync(ContextOptions options, string address)
        {
            var answer = await AskAsync(options with { SecretsDirectory = _secrets.Path }, server with { Url = address });
            Assert.Equal(ContextStatus.Denied, answer.Status);
            return answer.Reason;
        }
    }

    [Fact]
    public async Task Should_Deny_The_Tool_When_It_Can_Write_Or_The_Arguments_Do_Not_Fit()
    {
        var writable = await StartAsync(SchemaServerMode.Writable);
        Assert.Equal("The tool is not marked as read-only.", (await AskAsync(Allow(writable), await ApproveAsync(writable))).Reason);

        var url = await StartAsync();
        var server = await ApproveAsync(url);
        Assert.Contains("do not fit", (await AskAsync(Allow(url), server, new Dictionary<string, string> { ["unknown"] = "x" })).Reason);
        var other = server.Capabilities[0] with { Tool = "drop_schema" };
        Assert.Contains("not offer", (await AskAsync(Allow(url), server with { Capabilities = [other] })).Reason);
    }

    [Fact]
    public async Task Should_Show_What_Is_Offered_When_An_Operator_Discovers_A_Server()
    {
        var url = await StartAsync();

        var found = await new McpContextGateway(Allow(url)).DiscoverAsync(Server(url), Ct);

        Assert.Equal([(Tool, true, true), (Resource, false, true)], found.Select(static item => (item.Name, item.IsTool, item.ReadOnly)));
        Assert.Equal(found.Select(static item => item.Digest), (await new McpContextGateway(Allow(url)).DiscoverAsync(Server(url), Ct)).Select(static item => item.Digest));
        await Assert.ThrowsAsync<ContextException>(() => new McpContextGateway(new ContextOptions()).DiscoverAsync(Server(url), Ct));
    }

    private static async Task<ContextAnswer> AskAsync(ContextOptions options, ContextServerSettings server, Dictionary<string, string>? arguments = null) => Assert.Single(
        await new McpContextGateway(options).AskAsync(server, [new ContextQuestion(server.Capabilities[0], arguments ?? new() { ["contract"] = "x" })], Ct));

    private static Task<IReadOnlyList<ContextCall>> CallsAsync(AuditPipeline pipeline, AuditRun run) =>
        pipeline.DoAsync<IPlanStore, IReadOnlyList<ContextCall>>((plans, token) => plans.ListContextAsync(run.Id, token), Ct);

    private static async Task<RunReport> ReportAsync(AuditPipeline pipeline, AuditRun run)
    {
        var file = (await pipeline.QueryAsync(database => database.Reports.Where(row => row.RunId == run.Id && row.Format == ReportFormat.Json), Ct)).Single();
        var bytes = await pipeline.DoAsync<IArtifactFiles, byte[]?>((files, token) => files.ReadAsync(TestData.Shop, file.Sha256, token), Ct);
        return JsonSerializer.Deserialize<RunReport>(bytes, AuditMeshJson.Options)!;
    }

    private async Task<string> StartAsync(SchemaServerMode mode = SchemaServerMode.Normal)
    {
        var app = SchemaServer.SchemaServer.Create(["--urls", "http://127.0.0.1:0", "--environment", "Production", "--Logging:LogLevel:Default", "None"], mode, _credentials);
        _started.Add(app);
        await app.StartAsync(Ct);
        return app.Urls.Single() + "/mcp";
    }

    private ContextOptions Allow(string url) => new() { PrivateHosts = [new Uri(url).Authority], SecretsDirectory = _secrets.Path };

    private static ContextServerSettings Server(string url) =>
        new() { Id = "schema-catalog", Enabled = true, Url = url, CredentialsRef = SecretRef.Parse("secret:schema-catalog") };

    /// <summary>What an operator does with the command discover.</summary>
    private async Task<ContextServerSettings> ApproveAsync(string url) => Server(url) with
    {
        Capabilities = [.. (await new McpContextGateway(Allow(url)).DiscoverAsync(Server(url), Ct)).Select(static item => new ContextCapabilitySettings
        {
            Tool = item.IsTool ? item.Name : null,
            Resource = item.IsTool ? null : item.Name,
            Digest = item.Digest,
            Arguments = new Dictionary<string, string> { [item.IsTool ? "contract" : "name"] = item.IsTool ? "{contract}" : "{provider}" },
        })],
    };

    private async Task<AuditPipeline> PipelineAsync(ContextServerSettings server, string url)
    {
        var (api, web) = (RepositoryId.Parse("orders-api"), RepositoryId.Parse("orders-web"));
        var pipeline = await AuditPipeline.CreateAsync(
            postgres,
            Ct,
            settings => settings with
            {
                ContextServers = [server],
                Relationships = [new RelationshipSettings { Provider = api, Consumer = web, Type = ContractType.Http, Contract = "orders" }],
            },
            services => services.Replace(ServiceDescriptor.Singleton<IAgentProvider>(_provider)),
            Allow(url));
        _started.Add(pipeline);
        await pipeline.MoveAsync("orders-api", "guest-orders", Ct);
        await pipeline.MoveAsync("orders-web", "baseline", Ct);
        await pipeline.MoveAsync("orders-worker", "baseline", Ct);
        return pipeline;
    }

    /// <summary>The ordinary fake with a memory. It is asked under the same name.</summary>
    private sealed class RecordingProvider : IAgentProvider
    {
        private readonly FakeAgentProvider _inner = new();

        public ConcurrentQueue<AgentRequest> Requests { get; } = [];

        public string Id => _inner.Id;

        public Task<AgentCapabilities> ProbeAsync(CancellationToken ct) => _inner.ProbeAsync(ct);

        public IAsyncEnumerable<AgentEvent> ExecuteAsync(AgentRequest request, CancellationToken ct)
        {
            Requests.Enqueue(request);
            return _inner.ExecuteAsync(request, ct);
        }
    }
}
