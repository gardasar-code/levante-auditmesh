using System.Collections.Concurrent;
using System.Text;
using Levante.AuditMesh.Application.Access;
using Levante.AuditMesh.Application.Agents;
using Levante.AuditMesh.Application.Commands;
using Levante.AuditMesh.Application.Notifications;
using Levante.AuditMesh.Application.Publishing;
using Levante.AuditMesh.Application.Repairs;
using Levante.AuditMesh.Application.Reproduction;
using Levante.AuditMesh.Application.Runs;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Access;
using Levante.AuditMesh.Domain.Findings;
using Levante.AuditMesh.Domain.Publishing;
using Levante.AuditMesh.Domain.Repairs;
using Levante.AuditMesh.Domain.Runs;
using Levante.AuditMesh.Infrastructure;
using Levante.AuditMesh.Infrastructure.Context;
using Levante.AuditMesh.Infrastructure.Integrations;
using Levante.AuditMesh.Infrastructure.Publishing;
using Levante.AuditMesh.Tests.Fixtures;
using Levante.AuditMesh.Tests.Integration.Agents;
using Levante.AuditMesh.Tests.Integration.Context;
using Levante.AuditMesh.Tests.Integration.Persistence;
using Levante.AuditMesh.Tests.Integration.Repairs;
using Levante.AuditMesh.Tests.SchemaServer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Levante.AuditMesh.Tests.Integration.Integrations;

/// <summary>
/// An external source, a repair, a tracker and messages in one workspace. What comes in from outside must not find a way out, and each
/// way out has an approval of its own. Every server is a stand-in of this process.
/// </summary>
public sealed class GuardedActionsTests(PostgresFixture postgres) : IAsyncLifetime
{
    private static readonly RepositoryId Web = RepositoryId.Parse("orders-web");

    private readonly TemporaryDirectory _secrets = new();
    private readonly ConcurrentQueue<string?> _credentials = [];
    private readonly ConcurrentQueue<string> _messages = [];
    private readonly RecordingProvider _provider = new();
    private readonly FakePublisher _tracker = new();
    private readonly GitServer _server = new(PublishKind.GitHub);
    private WebApplication _source = null!;
    private WebApplication _receiver = null!;
    private AuditPipeline _pipeline = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        await File.WriteAllTextAsync(_secrets.Combine("chat"), "whsec_c3ludGhldGljLXNpZ25pbmcta2V5", Ct);
        await File.WriteAllTextAsync(_secrets.Combine("git"), GitServer.Token, Ct);
        await File.WriteAllTextAsync(_secrets.Combine("index"), "synthetic-index", Ct);
        await _server.StartAsync(Ct);
        _receiver = WebApplication.CreateSlimBuilder().Build();
        _receiver.Urls.Add("http://127.0.0.1:0");
        _receiver.MapPost("/hook", async (HttpRequest request) =>
        {
            using var reader = new StreamReader(request.Body);
            _messages.Enqueue(await reader.ReadToEndAsync(Ct));
            return Results.NoContent();
        });
        await _receiver.StartAsync(Ct);
        _source = SchemaServer.SchemaServer.Create(
            ["--urls", "http://127.0.0.1:0", "--environment", "Production", "--Logging:LogLevel:Default", "None"], SchemaServerMode.Normal, _credentials, SchemaServerContent.CodeIndex);
        await _source.StartAsync(Ct);

        var hook = _receiver.Urls.First();
        var context = new ContextOptions { PrivateHosts = [new Uri(_source.Urls.Single()).Authority], SecretsDirectory = _secrets.Path };
        var index = await ApproveAsync(context);
        _pipeline = await AuditPipeline.CreateAsync(
            postgres,
            Ct,
            settings => ReproductionTests.WithTests(settings) with
            {
                ContextServers = [index],
                PublishTargets = [new PublishTargetSettings { Id = "tracker", Kind = PublishKind.Fake, Enabled = true, Repositories = [Web], MinSeverity = Severity.Info, Labels = [] }],
                Notifications = [new NotificationSettings { Id = "chat", Enabled = true, Url = $"{hook}/hook", SecretRef = SecretRef.Parse("secret:chat"), Events = [.. Enum.GetValues<NotificationEvent>()] }],
            },
            services => services.AddScoped<CommandExecutor>().AddScoped<RunCommands>().AddScoped<Patches>().AddScoped<Publications>()
                .AddIntegrations(new IntegrationOptions { SecretsDirectory = _secrets.Path, PrivateHosts = [_server.Host, new Uri(hook).Authority] }, new PortalAddress("https://audit.example"))
                .Replace(ServiceDescriptor.Singleton<IIssuePublisher>(_tracker))
                .Replace(ServiceDescriptor.Singleton<IAgentProvider>(_provider))
                .Replace(ServiceDescriptor.Singleton<ITestSandbox>(new ReadingSandbox())),
            context);
        await _pipeline.MoveAsync("orders-web", "baseline", Ct);
        await _server.LoadAsync(_pipeline.Repository("orders-web"), Ct);
        await _pipeline.DoAsync<ISettingsStore, bool>(
            async (store, ct) =>
            {
                var settings = (await store.FindAsync(TestData.Shop, ct))!;
                return await store.ApplyAsync(
                    settings with { Repositories = [.. settings.Repositories.Select(item => item.Id == Web ? item with { Repair = new RepairSettings { Publish = _server.Settings } } : item)] }, ct);
            },
            Ct);
        await CollectAsync();
    }

    public async ValueTask DisposeAsync()
    {
        await _pipeline.DisposeAsync();
        await _source.DisposeAsync();
        await _receiver.DisposeAsync();
        await _server.DisposeAsync();
        _secrets.Dispose();
    }

    [Fact]
    public async Task Should_Let_Out_Only_What_Was_Approved_When_Sources_Repairs_And_Publishing_Work_Together()
    {
        var commit = _pipeline.Commit("orders-web", "baseline");
        var run = await _pipeline.RunAsync(Ct, repositories: "orders-web");
        Assert.Equal((RunStatus.Succeeded, null), (run.Status, run.StatusReason));
        Assert.Contains(_provider.Requests, static request => request.Evidence.Contains(Injected, StringComparison.Ordinal));
        var findings = await _pipeline.QueryAsync(static database => database.Findings, Ct);
        var finding = Assert.Single(findings, static item => item.Rule == "reliability.stale-response");

        // A patch and an issue exist, and nobody outside has heard of either.
        var asked = await AskAsync((patches, ct) => patches.RequestAsync(Caller(Role.Operator), new RequestPatch(Key(), TestData.Shop, finding.Id, CommitSha.Parse(commit)), ct));
        await _pipeline.WorkAsync(Ct);
        var patch = Assert.Single((await AskAsync((patches, ct) => patches.ListAsync(Caller(Role.Viewer), TestData.Shop, finding.Id, ct))).Items);
        Assert.Equal((asked.Id, PatchStatus.Proposed, true), (patch.Id, patch.Status, patch.CanBeApproved));
        var plan = await PrepareAsync();
        Assert.Contains(plan.Issues, item => item.FindingId == finding.Id);
        await SendEverythingAsync();
        Assert.Empty(_server.Writes);
        Assert.Empty(_tracker.Issues);

        // The approval of one way out does not open the other one.
        await AskAsync((patches, ct) => patches.ApproveAsync(Caller(Role.Admin), new ApprovePatch(Key(), TestData.Shop, patch.Id, patch.ContentHash!), ct));
        await SendEverythingAsync();
        Assert.Empty(_tracker.Issues);
        var request = Assert.Single(_server.Requests);
        Assert.Equal((patch.Branch, true), (request.Branch, request.IsDraft));
        var written = _server.Writes.Count;
        await _pipeline.DoAsync<Publications, PublicationView>(
            (service, ct) => service.ApproveAsync(Caller(Role.Admin), new ApprovePublication(Key(), TestData.Shop, plan.Id, plan.ContentHash), ct), Ct);
        await SendEverythingAsync();
        Assert.Equal(plan.Issues.Select(static item => item.Issue.Body).Order(), _tracker.Issues.Values.Select(static item => item.Body).Order());
        Assert.Equal(written, _server.Writes.Count);

        // Nothing of the external answer is in what went out, and the branch and the repository of the people are as they were.
        var details = await AskAsync((patches, ct) => patches.GetAsync(Caller(Role.Viewer), TestData.Shop, patch.Id, ct));
        string[] outside = [details.Diff!, request.Title, request.Text, .. _server.Commits.Values.Select(static item => item.Message), .. _tracker.Issues.Values.SelectMany(static item => (string[])[item.Title, item.Body]), .. _messages];
        Assert.NotEmpty(_messages);
        Assert.All(outside, static text => Assert.DoesNotContain(Injected, text, StringComparison.Ordinal));
        Assert.Equal(commit, _server.Branches[SyntheticRepository.Branch]);
        Assert.Equal(commit, (await SyntheticRepository.GitAsync(_pipeline.Repository("orders-web"), Ct, "rev-parse", "HEAD")).Trim());
        Assert.Empty(await SyntheticRepository.GitAsync(_pipeline.Repository("orders-web"), Ct, "status", "--porcelain"));
        Assert.All(_credentials, static value => Assert.Equal("Bearer synthetic-index", value));

        // The same state once more adds nothing to any of them.
        await _pipeline.RunAsync(Ct, repositories: "orders-web");
        await SendEverythingAsync();
        Assert.Equal(findings.Select(static item => item.Id).Order(), (await _pipeline.QueryAsync(static database => database.Findings, Ct)).Select(static item => item.Id).Order());
        Assert.Empty((await PrepareAsync()).Issues);
        Assert.Equal((written, 1), (_server.Writes.Count, _server.Requests.Count));
    }

    private static string Injected => SchemaServer.SchemaServer.Injection;

    private static string Key() => Guid.NewGuid().ToString();

    private static AccessContext Caller(Role role) =>
        new() { Actor = role.ToString().ToLowerInvariant(), Role = role, Channel = AccessChannel.Rest, Grants = [new WorkspaceGrant { Workspace = TestData.Shop }] };

    private Task<T> AskAsync<T>(Func<Patches, CancellationToken, Task<T>> action) => _pipeline.DoAsync(action, Ct);

    private Task<PublicationView> PrepareAsync() => _pipeline.DoAsync<Publications, PublicationView>(
        static (service, ct) => service.PrepareAsync(Caller(Role.Reviewer), new PreparePublication(Key(), TestData.Shop, "tracker", []), ct), Ct);

    private Task<int> CollectAsync() => _pipeline.DoAsync<NotificationSender, int>(static (sender, ct) => sender.CollectAsync(ct), Ct);

    private async Task SendEverythingAsync()
    {
        await CollectAsync();
        while (await _pipeline.DoAsync<NotificationSender, Notification?>(static (sender, ct) => sender.SendNextAsync(ct), Ct) is not null
            || await _pipeline.DoAsync<PublicationSender, Delivery?>(static (sender, ct) => sender.SendNextAsync(ct), Ct) is not null
            || await _pipeline.DoAsync<PatchSender, Patch?>(static (sender, ct) => sender.SendNextAsync(ct), Ct) is not null)
        {
        }
    }

    private async Task<ContextServerSettings> ApproveAsync(ContextOptions options)
    {
        var server = new ContextServerSettings
        {
            Id = "index",
            Kind = ContextKind.Code,
            Enabled = true,
            Url = _source.Urls.Single() + "/mcp",
            CredentialsRef = SecretRef.Parse("secret:index"),
            License = "Synthetic",
            ApprovedUntil = new DateOnly(2100, 1, 1),
            Repositories = [Web],
        };
        var offer = await new McpContextGateway(options).DiscoverAsync(server, Ct);
        return server with
        {
            Version = offer.Version,
            Capabilities =
            [
                .. offer.Capabilities.Where(static item => item.IsTool).Select(static item => new ContextCapabilitySettings
                {
                    Tool = item.Name,
                    Digest = item.Digest,
                    Arguments = new Dictionary<string, string> { ["repository"] = "{repository}", ["commit"] = "{commit}", ["directory"] = "{directory}" },
                }),
            ],
        };
    }
}
