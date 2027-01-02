using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using Levante.AuditMesh.Application;
using Levante.AuditMesh.Application.Queries;
using Levante.AuditMesh.Application.Repairs;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Findings;
using Levante.AuditMesh.Domain.Repairs;
using Levante.AuditMesh.Domain.Runs;
using Levante.AuditMesh.Persistence.Postgres;
using Levante.AuditMesh.Tests.Fixtures;
using Levante.AuditMesh.Tests.Integration.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Levante.AuditMesh.Tests.Integration.Api;

public sealed class OverviewTests(PostgresFixture postgres) : IAsyncLifetime
{
    private const string Workspace = "/api/v1/workspaces/shop";
    private AuditHost _host = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => _host = await AuditHost.CreateAsync(postgres, Ct);

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    [Fact]
    public async Task Should_Have_As_Many_Items_As_The_Number_Says_When_The_List_Has_The_Same_Filter()
    {
        await _host.RunAsync(Ct);
        await _host.RunAsync(Ct, "orders-api");
        using var client = _host.Client("viewer");
        using var reviewer = _host.Client("reviewer");
        var decided = (await GetAsync<Page<FindingView>>(client, $"{AuditHost.Findings}?repository=orders-api")).Items[0];
        using var triage = await AuditHost.PostAsync(
            reviewer, $"{AuditHost.Findings}/{decided.Id}/triage", new { status = "falsePositive", reason = "Synthetic.", expectedVersion = decided.Version }, "t", Ct);
        triage.EnsureSuccessStatusCode();

        // One finding is older than the period, another one was resolved in it.
        var others = (await GetAsync<Page<FindingView>>(client, $"{AuditHost.Findings}?status=open")).Items;
        await using (var scope = _host.Services.CreateAsyncScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<AuditMeshDbContext>();
            await database.Findings.Where(row => row.Id == others[0].Id)
                .ExecuteUpdateAsync(static row => row.SetProperty(static item => item.FirstObservedAt, DateTimeOffset.UtcNow.AddDays(-90)), Ct);
            await database.Findings.Where(row => row.Id == others[1].Id).ExecuteUpdateAsync(static row => row.SetProperty(static item => item.Status, FindingStatus.Resolved), Ct);
        }

        var overview = await GetAsync<OverviewView>(client, $"{Workspace}/overview?days=30");
        var since = Uri.EscapeDataString(overview.Since.ToString("O", CultureInfo.InvariantCulture));

        Assert.True(overview.Findings.Count >= 3);
        foreach (var item in overview.Findings)
        {
            Assert.Equal(item.Count, await CountAsync(client, $"{AuditHost.Findings}?status={Name(item.Status)}&severity={Name(item.Severity)}"));
        }

        Assert.Equal(await CountAsync(client, AuditHost.Findings + "?limit=200"), overview.Findings.Sum(static item => item.Count));
        Assert.Equal(overview.Changes.New, await CountAsync(client, $"{AuditHost.Findings}?newSince={since}"));
        Assert.Equal(overview.Findings.Sum(static item => item.Count) - 1, overview.Changes.New);
        Assert.Equal((1, 0), (overview.Changes.Resolved, overview.Changes.Regressed));
        Assert.Equal(1, await CountAsync(client, $"{AuditHost.Findings}?status=resolved&changedSince={since}"));
        Assert.Equal([new RunCount(RunStatus.Succeeded, 2)], overview.Runs);
        Assert.Equal(2, await CountAsync(client, $"{AuditHost.Runs}?status=succeeded&since={since}"));

        var repositories = await GetAsync<List<RepositoryState>>(client, $"{Workspace}/repositories");
        foreach (var item in repositories)
        {
            Assert.Equal(item.OpenFindings, await CountAsync(client, $"{AuditHost.Findings}?repository={item.Id}&status=open&status=regressed"));
        }

        Assert.Equal((repositories.Count, repositories.Count, 0, 0), (overview.Repositories.Total, overview.Repositories.Complete, overview.Repositories.Incomplete, overview.Repositories.Unknown));
        Assert.Equal(overview.Units.Checked, repositories.Sum(static item => item.Last!.Units.Checked));

        // The provider of the tests reports no tokens. That is not zero.
        Assert.Equal((overview.Usage.Calls, null, null), (overview.Usage.CallsWithoutUsage, overview.Usage.InputTokens, overview.Usage.OutputTokens));
        Assert.True(overview.Usage.Calls > 0);
    }

    [Fact]
    public async Task Should_Not_Look_Complete_When_The_Last_Audit_Is_Partial_Or_Missing()
    {
        using var client = _host.Client("viewer");
        var before = await GetAsync<OverviewView>(client, $"{Workspace}/overview");
        Assert.Equal((0, before.Repositories.Total), (before.Repositories.Complete, before.Repositories.Unknown));
        Assert.Null(before.LastComplete);
        Assert.Equal(new UsageTotals(0, 0, null, null), before.Usage);

        var complete = await _host.RunAsync(Ct);
        var partial = await _host.RunAsync(Ct, "orders-api");
        await using (var scope = _host.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<AuditMeshDbContext>().Runs.Where(row => row.Id == Guid.Parse(partial))
                .ExecuteUpdateAsync(static row => row.SetProperty(static item => item.Status, RunStatus.Partial), Ct);
        }

        var state = (await GetAsync<List<RepositoryState>>(client, $"{Workspace}/repositories")).ToDictionary(static item => item.Id.Value);
        Assert.Equal((RepositoryCoverage.Incomplete, partial, complete), (state["orders-api"].Coverage, state["orders-api"].Last!.RunId.ToString(), state["orders-api"].LastComplete!.RunId.ToString()));
        Assert.Equal((RepositoryCoverage.Complete, complete), (state["orders-web"].Coverage, state["orders-web"].Last!.RunId.ToString()));
        Assert.Matches("^[0-9a-f]{40}$", state["orders-api"].Last!.Commit!.Value.Value);
        var after = await GetAsync<OverviewView>(client, $"{Workspace}/overview");
        Assert.Equal((1, complete), (after.Repositories.Incomplete, after.LastComplete!.Id.ToString()));
    }

    [Fact]
    public async Task Should_Count_What_Waits_For_A_Person_When_A_Repair_Can_Be_Allowed_Or_A_Decision_Ends()
    {
        await _host.RunAsync(Ct);
        using var client = _host.Client("viewer");
        var findings = (await GetAsync<Page<FindingView>>(client, AuditHost.Findings)).Items;
        var run = (await GetAsync<Page<RunView>>(client, AuditHost.Runs)).Items[0].Id;
        var now = DateTimeOffset.UtcNow;
        var target = new RepairPublishSettings { Kind = PublishKind.GitHub, Project = "example/orders", CredentialsRef = SecretRef.Parse("secret:synthetic") };
        await _host.ApplyAsync(settings => settings with { Repositories = [.. settings.Repositories.Select(item => item with { Repair = new RepairSettings { Publish = target } })] }, Ct);
        await using (var scope = _host.Services.CreateAsyncScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<AuditMeshDbContext>();

            var place = scope.ServiceProvider.GetServices<IPatchPublisher>().First(static item => item.Kind == PublishKind.GitHub).Describe(target);

            // Two of one finding count once. The others cannot be allowed.
            Add(findings[0], static patch => patch);
            Add(findings[0], static patch => patch);
            Add(findings[1], static patch => patch with { Check = PatchCheck.NotTested });
            Add(findings[1], static patch => patch with { Destination = null });
            Add(findings[1], patch => patch with { ExpiresAt = now.AddMinutes(-1) });
            Add(findings[1], static patch => patch with { FindingVersion = patch.FindingVersion + 1 });
            Add(findings[1], static patch => patch with { Destination = patch.Destination + "-old" });
            Add(findings[2], static patch => patch);
            Add(findings[2], static patch => patch with { Status = PatchStatus.Published });
            await database.SaveChangesAsync(Ct);
            await EndAsync(findings[0].Id, now.AddDays(6));
            await EndAsync(findings[1].Id, now.AddDays(8));

            void Add(FindingView finding, Func<Patch, Patch> change) => database.Add(change(new Patch
            {
                Id = Guid.CreateVersion7(),
                Workspace = WorkspaceId.Parse("shop"),
                FindingId = finding.Id,
                FindingVersion = finding.Version,
                Repository = finding.Repositories[0],
                Commit = CommitSha.Parse(new string('a', 40)),
                RunId = run,
                Status = PatchStatus.Proposed,
                Check = PatchCheck.Repaired,
                Destination = $"{place}#{SyntheticRepository.Branch}",
                RequestedBy = "operator",
                CreatedAt = now,
                ExpiresAt = now.AddDays(1),
                AvailableAt = now,
            }));

            Task EndAsync(Guid id, DateTimeOffset end) => database.Findings.Where(row => row.Id == id).ExecuteUpdateAsync(
                row => row.SetProperty(static item => item.Status, FindingStatus.AcceptedRisk).SetProperty(static item => item.ExpiresAt, end), Ct);
        }

        var overview = await GetAsync<OverviewView>(client, $"{Workspace}/overview");

        Assert.Equal((1, 1), (overview.RepairsWaiting, overview.DecisionsEnding));
        Assert.Equal(1, await CountAsync(client, $"{AuditHost.Findings}?repairWaiting=true"));
        var before = Uri.EscapeDataString(overview.EndingBefore!.Value.ToString("O", CultureInfo.InvariantCulture));
        Assert.Equal(findings[0].Id, Assert.Single((await GetAsync<Page<FindingView>>(client, $"{AuditHost.Findings}?endsBefore={before}")).Items).Id);
    }

    [Theory]
    [InlineData(RunStatus.Cancelled)]
    [InlineData(RunStatus.Failed)]
    public async Task Should_Keep_The_Coverage_When_A_Later_Audit_Ends_Without_Results(RunStatus status)
    {
        using var client = _host.Client("viewer");
        var complete = await _host.RunAsync(Ct);
        var before = await GetAsync<OverviewView>(client, $"{Workspace}/overview");
        var later = await _host.RunAsync(Ct, "orders-api");
        await using (var scope = _host.Services.CreateAsyncScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<AuditMeshDbContext>();
            await database.Runs.Where(row => row.Id == Guid.Parse(later)).ExecuteUpdateAsync(row => row.SetProperty(static item => item.Status, status), Ct);
        }

        var state = (await GetAsync<List<RepositoryState>>(client, $"{Workspace}/repositories")).ToDictionary(static item => item.Id.Value);
        var api = state["orders-api"];
        Assert.Equal((RepositoryCoverage.Complete, complete), (api.Coverage, api.Last!.RunId.ToString()));
        Assert.Equal((later, status), (api.Later!.RunId.ToString(), api.Later.Status));
        Assert.Null(state["orders-web"].Later);
        Assert.Equal(before.Units, (await GetAsync<OverviewView>(client, $"{Workspace}/overview")).Units);

        // Links come only from an audit of several repositories.
        Assert.Equal(complete, api.LinksRunId.ToString());
    }

    [Fact]
    public async Task Should_Count_Only_What_The_Caller_Sees_When_The_Scope_Is_Limited()
    {
        await _host.RunAsync(Ct);
        using var limited = _host.Client("api-only");
        using var stranger = _host.Client("stranger");

        var overview = await GetAsync<OverviewView>(limited, $"{Workspace}/overview");
        Assert.Empty(overview.Runs);
        Assert.Equal((1, 1, 0), (overview.Repositories.Total, overview.Repositories.Unknown, overview.Usage.Calls));
        Assert.Equal(await CountAsync(limited, AuditHost.Findings), overview.Findings.Sum(static item => item.Count));
        Assert.Null(overview.LastComplete);
        var repositories = await limited.GetStringAsync($"{Workspace}/repositories", Ct);
        Assert.DoesNotContain("orders-web", repositories);

        // An audit of the one repository is visible.
        var own = await _host.RunAsync(Ct, "orders-api");
        Assert.Equal(own, (await GetAsync<List<RepositoryState>>(limited, $"{Workspace}/repositories")).Single().Last!.RunId.ToString());

        foreach (var path in (string[])["overview", "repositories"])
        {
            using var response = await stranger.GetAsync($"{Workspace}/{path}", Ct);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }

        using var wrong = await limited.GetAsync($"{Workspace}/overview?days=366", Ct);
        Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);
    }

    private static string Name<T>(T value)
        where T : struct, Enum => char.ToLowerInvariant(value.ToString()[0]) + value.ToString()[1..];

    private static async Task<T> GetAsync<T>(HttpClient client, string path) => (await client.GetFromJsonAsync<T>(path, AuditMeshJson.Options, Ct))!;

    private static async Task<int> CountAsync(HttpClient client, string path)
    {
        var page = await GetAsync<Page<object>>(client, path);
        Assert.Null(page.NextCursor);
        return page.Items.Count;
    }
}
