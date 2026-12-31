using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using Levante.AuditMesh.Application;
using Levante.AuditMesh.Application.Access;
using Levante.AuditMesh.Application.Alerts;
using Levante.AuditMesh.Application.Artifacts;
using Levante.AuditMesh.Application.Commands;
using Levante.AuditMesh.Application.Notifications;
using Levante.AuditMesh.Application.Publishing;
using Levante.AuditMesh.Application.Reports;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Access;
using Levante.AuditMesh.Domain.Alerts;
using Levante.AuditMesh.Domain.Findings;
using Levante.AuditMesh.Domain.Graph;
using Levante.AuditMesh.Domain.Publishing;
using Levante.AuditMesh.Domain.Runs;
using Levante.AuditMesh.Infrastructure;
using Levante.AuditMesh.Infrastructure.Integrations;
using Levante.AuditMesh.Infrastructure.Publishing;
using Levante.AuditMesh.Tests.Integration.Persistence;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Levante.AuditMesh.Tests.Integration.Integrations;

/// <summary>All integrations at once in one workspace: each does its part, and none weakens what the audit promises.</summary>
public sealed class CombinedTests(PostgresFixture postgres) : IAsyncLifetime
{
    private const string Canary = "canary-alert-text";

    private static readonly RepositoryId Api = RepositoryId.Parse("orders-api");
    private static readonly RepositoryId Web = RepositoryId.Parse("orders-web");
    private static readonly string[] Names = ["orders-api", "orders-web", "orders-worker"];

    private readonly TemporaryDirectory _secrets = new();
    private readonly ConcurrentQueue<string> _messages = [];
    private readonly FakePublisher _tracker = new();
    private WebApplication _receiver = null!;
    private AuditPipeline _pipeline = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        await File.WriteAllTextAsync(_secrets.Combine("chat"), "whsec_c3ludGhldGljLXNpZ25pbmcta2V5", Ct);
        _receiver = WebApplication.CreateSlimBuilder().Build();
        _receiver.Urls.Add("http://127.0.0.1:0");
        _receiver.MapPost("/hook", async (HttpRequest request) =>
        {
            using var reader = new StreamReader(request.Body);
            _messages.Enqueue(await reader.ReadToEndAsync(Ct));
            return Results.NoContent();
        });
        await _receiver.StartAsync(Ct);
        var address = _receiver.Urls.First();
        _pipeline = await AuditPipeline.CreateAsync(
            postgres,
            Ct,
            settings => settings with
            {
                Relationships = [new RelationshipSettings { Provider = Api, Consumer = Web, Type = ContractType.Http, Contract = "orders" }],
                AlertSources = [new AlertSourceSettings { Id = "ci", Enabled = true, Repositories = [Api], Tools = ["synthetic-lint"] }],
                PublishTargets =
                [
                    new PublishTargetSettings
                    {
                        Id = "tracker",
                        Kind = PublishKind.Fake,
                        Enabled = true,
                        Repositories = [.. Names.Select(RepositoryId.Parse)],
                        MinSeverity = Severity.Info,
                        Labels = [],
                    },
                ],
                Notifications =
                [
                    new NotificationSettings { Id = "chat", Enabled = true, Url = $"{address}/hook", SecretRef = SecretRef.Parse("secret:chat"), Events = [.. Enum.GetValues<NotificationEvent>()] },
                ],
            },
            services => services
                .AddScoped<CommandExecutor>()
                .AddScoped<Publications>()
                .AddScoped<AlertImports>()
                .AddIntegrations(new IntegrationOptions { PrivateHosts = [new Uri(address).Authority], SecretsDirectory = _secrets.Path }, new PortalAddress("https://audit.example"))
                .Replace(ServiceDescriptor.Singleton<IIssuePublisher>(_tracker)));
        await _pipeline.MoveAsync("orders-api", "baseline", Ct);
        await _pipeline.MoveAsync("orders-web", "baseline", Ct);
        await CollectAsync();
    }

    public async ValueTask DisposeAsync()
    {
        await _pipeline.DisposeAsync();
        await _receiver.DisposeAsync();
        _secrets.Dispose();
    }

    [Fact]
    public async Task Should_Keep_Every_Promise_Of_The_Audit_When_All_Integrations_Are_On()
    {
        await _pipeline.RunAsync(Ct);
        await _pipeline.MoveAsync("orders-api", "guest-orders", Ct);
        await ImportAsync();
        var sources = await SourcesAsync();

        var run = await _pipeline.RunAsync(Ct, RunMode.Incremental);

        // The audit: exact commits, and nothing is a finding that the verifier has not confirmed.
        Assert.Equal(RunStatus.Succeeded, run.Status);
        var report = JsonSerializer.Deserialize<RunReport>(await ReportAsync(run, ReportFormat.Json), AuditMeshJson.Options)!;
        var confirmed = await _pipeline.QueryAsync(static database => database.Candidates.Where(static row => row.Status == CandidateStatus.Confirmed), Ct);
        var findings = await _pipeline.QueryAsync(static database => database.Findings, Ct);
        Assert.NotEmpty(findings);
        Assert.All(findings, finding => Assert.Contains(confirmed, item => item.Rule == finding.Rule));
        Assert.Equal(sources, await SourcesAsync());

        // The hints: an alert and a changed contract are in the report under their own names.
        Assert.Equal(1, Assert.Single(report.Alerts).Current);
        var comparison = Assert.Single(report.Contracts, static item => item.Consumer == Web).Comparison;
        Assert.Equal((Compatibility.Breaking, _pipeline.Commit("orders-api", "baseline")), (comparison.Result, comparison.Before.Commit.Value));
        using var sarif = JsonDocument.Parse(await ReportAsync(run, ReportFormat.Sarif));
        Assert.Equal("2.1.0", sarif.RootElement.GetProperty("version").GetString());

        // The messages: one for each audit, with numbers only.
        Assert.Equal(2, await CollectAsync());
        await DeliverAsync();
        Assert.Equal(2, _messages.Count);
        Assert.All(_messages, message =>
        {
            Assert.DoesNotContain(Canary, message, StringComparison.Ordinal);
            Assert.DoesNotContain(".cs", message, StringComparison.Ordinal);
            Assert.All(findings, finding => Assert.DoesNotContain(finding.Title, message, StringComparison.Ordinal));
        });

        // The tracker: not a word before the approval, and then exactly the approved text.
        var plan = await PrepareAsync();
        Assert.NotEmpty(plan.Issues);
        await PublishAsync();
        Assert.Empty(_tracker.Issues);
        await _pipeline.DoAsync<Publications, PublicationView>(
            (service, ct) => service.ApproveAsync(Access(Role.Admin), new ApprovePublication(Guid.NewGuid().ToString(), TestData.Shop, plan.Id, plan.ContentHash), ct), Ct);
        await PublishAsync();
        Assert.Equal(plan.Issues.Select(static item => item.Issue.Body).Order(), _tracker.Issues.Values.Select(static item => item.Body).Order());
        Assert.All(_tracker.Issues.Values, static item => Assert.DoesNotContain(Canary, item.Body, StringComparison.Ordinal));

        // The same state once more: no second finding, issue or message about the past.
        await _pipeline.RunAsync(Ct, RunMode.Incremental);
        Assert.Equal(findings.Select(static item => item.Id).Order(), (await _pipeline.QueryAsync(static database => database.Findings, Ct)).Select(static item => item.Id).Order());
        Assert.Empty((await PrepareAsync()).Issues);
        Assert.Equal(1, await CollectAsync());
        Assert.Equal(sources, await SourcesAsync());
    }

    private static AccessContext Access(Role role) => new() { Actor = "tester", Role = role, Channel = AccessChannel.Rest, Grants = [new WorkspaceGrant { Workspace = TestData.Shop }] };

    private Task ImportAsync()
    {
        var content = Encoding.UTF8.GetBytes($$"""
            {"version":"2.1.0","runs":[{"tool":{"driver":{"name":"synthetic-lint","version":"3"} },"results":[{"ruleId":"L1","message":{"text":"{{Canary}}"},
            "locations":[{"physicalLocation":{"artifactLocation":{"uri":"src/Orders.Api/StockCounter.cs"},"region":{"startLine":9,"endLine":20} } }]}]}]}
            """);
        var command = new ImportAlerts
        {
            IdempotencyKey = Guid.NewGuid().ToString(),
            Workspace = TestData.Shop,
            Source = "ci",
            Repository = Api,
            Commit = CommitSha.Parse(_pipeline.Commit("orders-api", "guest-orders")),
            ContentHash = string.Empty,
        };
        return _pipeline.DoAsync<AlertImports, AlertImportResult>((service, ct) => service.ImportAsync(Access(Role.Operator), command, content, ct), Ct);
    }

    private async Task<byte[]> ReportAsync(AuditRun run, ReportFormat format)
    {
        var sha256 = Assert.Single(await _pipeline.QueryAsync(database => database.Reports.Where(row => row.RunId == run.Id && row.Format == format), Ct)).Sha256;
        return (await _pipeline.DoAsync<IArtifactFiles, byte[]?>((files, ct) => files.ReadAsync(TestData.Shop, sha256, ct), Ct))!;
    }

    private Task<PublicationView> PrepareAsync() => _pipeline.DoAsync<Publications, PublicationView>(
        static (service, ct) => service.PrepareAsync(Access(Role.Reviewer), new PreparePublication(Guid.NewGuid().ToString(), TestData.Shop, "tracker", []), ct), Ct);

    private async Task PublishAsync()
    {
        while (await _pipeline.DoAsync<PublicationSender, Delivery?>(static (sender, ct) => sender.SendNextAsync(ct), Ct) is not null)
        {
        }
    }

    private Task<int> CollectAsync() => _pipeline.DoAsync<NotificationSender, int>(static (sender, ct) => sender.CollectAsync(ct), Ct);

    private async Task DeliverAsync()
    {
        while (await _pipeline.DoAsync<NotificationSender, Notification?>(static (sender, ct) => sender.SendNextAsync(ct), Ct) is not null)
        {
        }
    }

    /// <summary>Every file of the sources with its content. An audit must not leave a trace there.</summary>
    private async Task<IReadOnlyList<string>> SourcesAsync()
    {
        var files = new List<string>();
        foreach (var path in Names.SelectMany(name => Directory.EnumerateFiles(_pipeline.Repository(name), "*", SearchOption.AllDirectories)).Order(StringComparer.Ordinal))
        {
            files.Add($"{path} {Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(await File.ReadAllBytesAsync(path, Ct)))}");
        }

        return files;
    }
}
