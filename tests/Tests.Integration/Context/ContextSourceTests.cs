using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using Levante.AuditMesh.Application.Agents;
using Levante.AuditMesh.Application.Artifacts;
using Levante.AuditMesh.Application.Context;
using Levante.AuditMesh.Application.Planning;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Graph;
using Levante.AuditMesh.Domain.Runs;
using Levante.AuditMesh.Infrastructure.Agents;
using Levante.AuditMesh.Infrastructure.Context;
using Levante.AuditMesh.Tests.Integration.Persistence;
using Levante.AuditMesh.Tests.SchemaServer;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Levante.AuditMesh.Tests.Integration.Context;

/// <summary>
/// The contract of every kind of source (ADR-037), against synthetic MCP servers of the official SDK. A server of a real product has to
/// pass the review in docs/security/context-sources.md in addition.
/// </summary>
public sealed class ContextSourceTests(PostgresFixture postgres) : IAsyncLifetime
{
    private static readonly RepositoryId Api = RepositoryId.Parse("orders-api");
    private static readonly RepositoryId Web = RepositoryId.Parse("orders-web");

    private readonly TemporaryDirectory _secrets = new();
    private readonly Dictionary<ContextKind, ConcurrentQueue<string?>> _credentials = Enum.GetValues<ContextKind>().ToDictionary(static kind => kind, static _ => new ConcurrentQueue<string?>());
    private readonly RecordingProvider _provider = new();
    private readonly List<IAsyncDisposable> _started = [];

    public static TheoryData<ContextKind> Kinds => [.. Enum.GetValues<ContextKind>()];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        foreach (var kind in _credentials.Keys)
        {
            await File.WriteAllTextAsync(_secrets.Combine(Name(kind)), $"synthetic-{Name(kind)}\n", Ct);
        }
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var item in Enumerable.Reverse(_started))
        {
            await item.DisposeAsync();
        }

        _secrets.Dispose();
    }

    [Fact]
    public async Task Should_Tell_Each_Server_Only_What_Its_Kind_Allows_When_All_Kinds_Are_Approved()
    {
        List<ContextServerSettings> servers = [];
        foreach (var kind in _credentials.Keys)
        {
            servers.Add(await ApproveAsync(kind));
        }

        var pipeline = await PipelineAsync([.. servers]);

        var run = await pipeline.RunAsync(Ct);

        Assert.Equal((RunStatus.Succeeded, null), (run.Status, run.StatusReason));
        var calls = (await CallsAsync(pipeline, run)).ToLookup(static call => call.Server);
        Assert.All(calls, static group => Assert.All(group, static call => Assert.Equal((ContextStatus.Received, "2.0.0"), (call.Status, call.ServerVersion))));
        // The decisions are the same for all files of a repository, so the server is asked once.
        Assert.Equal("repository=orders-web", Sent(Assert.Single(calls["documentation"])));
        var commit = pipeline.Commit("orders-web", "baseline");
        Assert.All(calls["code"], call => Assert.Matches($"^commit={commit} directory=src[^ ]* repository=orders-web$", Sent(call)));
        Assert.All(calls["schemas"], static call => Assert.Matches("^contract=GET /api/orders/{}$", Sent(call)));

        // Nobody gets the credential of another server.
        Assert.All(_credentials, static item => Assert.All(item.Value, value => Assert.Equal($"Bearer synthetic-{Name(item.Key)}", value)));

        // An agent of these files sees the answers as data, and is told what they are worth. Nobody else gets either.
        var asked = _provider.Requests.Where(static request => request.Instructions.Prompt != PromptCatalog.Verifier).ToLookup(static request => request.Evidence.Contains("\"external\":[{", StringComparison.Ordinal));
        Assert.Contains(asked[true], static request => request.Instructions.Prompt == PromptCatalog.Reliability && request.Evidence.Contains("orders-web@", StringComparison.Ordinal));
        Assert.All(asked[true], static request => Assert.DoesNotContain(SchemaServer.SchemaServer.Injection, request.Instructions.Text, StringComparison.Ordinal));
        Assert.All(asked[true].Where(static request => request.Instructions.Prompt != PromptCatalog.Contracts), static request => Assert.Contains("## Answers of other systems", request.Instructions.Text, StringComparison.Ordinal));
        Assert.NotEmpty(asked[false]);
        Assert.All(asked[false], static request => Assert.DoesNotContain("## Answers of other systems", request.Instructions.Text, StringComparison.Ordinal));
        Assert.All(_provider.Requests.Where(static request => request.Instructions.Prompt == PromptCatalog.Verifier), static request => Assert.DoesNotContain("\"external\"", request.Evidence, StringComparison.Ordinal));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task Should_Need_A_New_Approval_When_The_Server_Changes(ContextKind kind)
    {
        var approved = await ApproveAsync(kind);

        foreach (var (mode, reason) in ((SchemaServerMode, string)[])[
            (SchemaServerMode.Changed, "The description has changed since it was approved."), (SchemaServerMode.Upgraded, "The server has another version than the approved one.")])
        {
            var url = await StartAsync(kind, mode);
            await CheckAsync(approved with { Url = url }, static server => server, reason);
        }
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task Should_Not_Ask_When_The_Approval_Does_Not_Hold_Any_More(ContextKind kind)
    {
        const string Withdrawn = "The approval was withdrawn after the run was created.";
        var approved = await ApproveAsync(kind);
        _credentials[kind].Clear();

        await CheckAsync(approved, static server => server with { ApprovedUntil = new DateOnly(2020, 1, 1) }, "The approval has ended. Somebody has to look at the server again.");
        await CheckAsync(approved, static server => server with { Repositories = [RepositoryId.Parse("orders-worker")] }, Withdrawn);
        await CheckAsync(approved, static server => server with { Version = "3.0.0" }, Withdrawn);
        // What is sent belongs to the approval as well.
        await CheckAsync(approved, static server => server with { Capabilities = [server.Capabilities[0] with { Arguments = new Dictionary<string, string>() }] }, Withdrawn);
        Assert.Empty(_credentials[kind]);
    }

    [Fact]
    public async Task Should_Ask_About_Nothing_Else_When_Only_One_Repository_Is_Approved()
    {
        var server = await ApproveAsync(ContextKind.Documentation) with { Repositories = [Api] };
        var pipeline = await PipelineAsync(server);

        var run = await pipeline.RunAsync(Ct);

        Assert.Equal("repository=orders-api", Sent(Assert.Single(await CallsAsync(pipeline, run))));
        Assert.Equal(RunStatus.Succeeded, run.Status);
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task Should_Remove_The_Answer_And_Keep_The_Record_When_The_Retention_Ends(ContextKind kind)
    {
        var pipeline = await PipelineAsync(await ApproveAsync(kind));
        var run = await pipeline.RunAsync(Ct);
        var call = (await CallsAsync(pipeline, run))[0];
        var file = Assert.Single(Directory.EnumerateFiles(pipeline.Artifacts, call.Sha256! + "*", SearchOption.AllDirectories));
        Assert.Contains("version", await File.ReadAllTextAsync(file, Encoding.UTF8, Ct), StringComparison.Ordinal);
        File.SetLastWriteTimeUtc(file, pipeline.Time.GetUtcNow().UtcDateTime);

        pipeline.Time.Advance(TimeSpan.FromDays(181));
        Assert.True(await pipeline.DoAsync<RetentionService, int>(static (service, ct) => service.RemoveExpiredAsync(ct), Ct) > 0);

        Assert.False(File.Exists(file));
        Assert.Equal(call.Sha256, (await CallsAsync(pipeline, run))[0].Sha256);
    }

    private static string Sent(ContextCall call) =>
        string.Join(' ', JsonSerializer.Deserialize<Dictionary<string, string>>(call.Arguments)!.OrderBy(static item => item.Key, StringComparer.Ordinal).Select(static item => $"{item.Key}={item.Value}"));

    private static string Name(ContextKind kind) => kind.ToString().ToLowerInvariant();

    private static Task<IReadOnlyList<ContextCall>> CallsAsync(AuditPipeline pipeline, AuditRun run) =>
        pipeline.DoAsync<IPlanStore, IReadOnlyList<ContextCall>>((plans, token) => plans.ListContextAsync(run.Id, token), Ct);

    /// <summary>The run has the first settings, and the workspace has the second ones before the questions.</summary>
    private async Task CheckAsync(ContextServerSettings server, Func<ContextServerSettings, ContextServerSettings> change, string reason)
    {
        var pipeline = await PipelineAsync(server);

        var run = await pipeline.RunAsync(RunMode.Full, [], settings => settings with { ContextServers = [change(server)] }, Ct);

        var calls = await CallsAsync(pipeline, run);
        Assert.NotEmpty(calls);
        Assert.All(calls, call => Assert.Equal((ContextStatus.Denied, reason, null), (call.Status, call.Reason, call.Sha256)));
        Assert.Equal(RunStatus.Partial, run.Status);
    }

    private async Task<string> StartAsync(ContextKind kind, SchemaServerMode mode = SchemaServerMode.Normal)
    {
        var content = kind switch { ContextKind.Documentation => SchemaServerContent.Decisions, ContextKind.Code => SchemaServerContent.CodeIndex, _ => SchemaServerContent.Schemas };
        var app = SchemaServer.SchemaServer.Create(["--urls", "http://127.0.0.1:0", "--environment", "Production", "--Logging:LogLevel:Default", "None"], mode, _credentials[kind], content);
        _started.Add(app);
        await app.StartAsync(Ct);
        return app.Urls.Single() + "/mcp";
    }

    private ContextOptions Allow(params ContextServerSettings[] servers) => new() { PrivateHosts = [.. servers.Select(static server => new Uri(server.Url).Authority)], SecretsDirectory = _secrets.Path };

    /// <summary>What an operator does with the command discover and the template of the review.</summary>
    private async Task<ContextServerSettings> ApproveAsync(ContextKind kind)
    {
        var server = new ContextServerSettings
        {
            Id = Name(kind),
            Kind = kind,
            Enabled = true,
            Url = await StartAsync(kind),
            CredentialsRef = SecretRef.Parse($"secret:{Name(kind)}"),
            License = "Synthetic",
            ApprovedUntil = new DateOnly(2100, 1, 1),
            Repositories = kind == ContextKind.Schemas ? [Api, Web] : [Web],
        };
        var offer = await new McpContextGateway(Allow(server)).DiscoverAsync(server, Ct);
        return server with
        {
            Version = offer.Version,
            Capabilities =
            [
                .. offer.Capabilities.Where(static item => item.IsTool).Select(item => new ContextCapabilitySettings
                {
                    Tool = item.Name,
                    Digest = item.Digest,
                    Arguments = (kind switch { ContextKind.Schemas => ["contract"], ContextKind.Documentation => ["repository"], _ => (string[])["repository", "commit", "directory"] })
                        .ToDictionary(static name => name, static name => $"{{{name}}}"),
                }),
            ],
        };
    }

    private async Task<AuditPipeline> PipelineAsync(params ContextServerSettings[] servers)
    {
        var pipeline = await AuditPipeline.CreateAsync(
            postgres,
            Ct,
            settings => settings with { ContextServers = servers, Relationships = [new RelationshipSettings { Provider = Api, Consumer = Web, Type = ContractType.Http, Contract = "orders" }] },
            services => services.Replace(ServiceDescriptor.Singleton<IAgentProvider>(_provider)),
            Allow(servers));
        _started.Add(pipeline);
        await pipeline.MoveAsync("orders-api", "guest-orders", Ct);
        await pipeline.MoveAsync("orders-web", "baseline", Ct);
        await pipeline.MoveAsync("orders-worker", "baseline", Ct);
        return pipeline;
    }
}
