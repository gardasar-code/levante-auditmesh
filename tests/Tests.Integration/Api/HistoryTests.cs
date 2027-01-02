using System.Net;
using System.Net.Http.Json;
using Levante.AuditMesh.Application;
using Levante.AuditMesh.Application.Queries;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Findings;
using Levante.AuditMesh.Domain.Runs;
using Levante.AuditMesh.Persistence.Postgres;
using Levante.AuditMesh.Tests.Integration.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Levante.AuditMesh.Tests.Integration.Api;

public sealed class HistoryTests(PostgresFixture postgres) : IAsyncLifetime
{
    private const string Trends = "/api/v1/workspaces/shop/trends";
    private static readonly RepositoryId Api = RepositoryId.Parse("orders-api");
    private AuditHost _host = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => _host = await AuditHost.CreateAsync(postgres, Ct);

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    [Fact]
    public async Task Should_Compare_Only_Repositories_Checked_In_Both_Periods_When_One_Was_Checked_Once()
    {
        // Everything 40 days ago, and only one of the repositories again now.
        await MoveBackAsync(await _host.RunAsync(Ct), 40);
        await _host.RunAsync(Ct, "orders-api");
        using var client = _host.Client("viewer");

        var trends = await GetAsync<TrendsView>(client, Trends);

        Assert.Equal([Api], trends.Compared);
        var states = trends.Repositories.ToDictionary(static item => item.Repository.Value, static item => (item.Previous, item.Current));
        Assert.Equal((PeriodCoverage.Complete, PeriodCoverage.Complete), states["orders-api"]);
        Assert.Equal((PeriodCoverage.Complete, PeriodCoverage.Stale), states["orders-web"]);

        // A finding that also concerns another repository is not about the compared one alone.
        var own = (await GetAsync<Page<FindingView>>(client, AuditHost.Findings)).Items.Where(static item => item.Repositories.SequenceEqual([Api])).ToList();
        Assert.NotEmpty(own);
        Assert.Equal((own.Count, own.Count, 0), (trends.Previous.New, trends.Previous.Open, trends.Previous.Resolved));
        Assert.Equal((0, own.Count), (trends.Current.New, trends.Current.Open));
        Assert.Equal(trends.Previous.To, trends.Current.From);
        Assert.Equal(trends.Previous.To - trends.Previous.From, trends.Current.To - trends.Current.From);

        // The denominator of the points never changes, and nothing is known before the first audit.
        Assert.All(trends.Points, item => Assert.Equal(states.Count, item.Fresh + item.Stale + item.Unknown));
        Assert.Equal((0, states.Count), (trends.Points[0].Open, trends.Points[0].Unknown));
        Assert.Equal((1, states.Count - 1), (trends.Points[^1].Fresh, trends.Points[^1].Stale));
        Assert.Equal(13, trends.Points.Count);
    }

    [Fact]
    public async Task Should_Tell_Partial_From_Stale_And_Never_Checked_When_Nothing_Can_Be_Compared()
    {
        using var client = _host.Client("viewer");
        var empty = await GetAsync<TrendsView>(client, Trends);
        Assert.All(empty.Repositories, static item => Assert.Equal((PeriodCoverage.None, PeriodCoverage.None), (item.Previous, item.Current)));

        await MoveBackAsync(await _host.RunAsync(Ct), 40);
        var partial = Guid.Parse(await _host.RunAsync(Ct, "orders-api"));
        await DoAsync(database => database.Runs.Where(row => row.Id == partial).ExecuteUpdateAsync(static row => row.SetProperty(static item => item.Status, RunStatus.Partial), Ct));

        var trends = await GetAsync<TrendsView>(client, Trends);
        Assert.Empty(trends.Compared);
        Assert.Equal((0, 0), (trends.Previous.New, trends.Current.Open));
        var states = trends.Repositories.ToDictionary(static item => item.Repository.Value, static item => item.Current);
        Assert.Equal((PeriodCoverage.Partial, PeriodCoverage.Stale), (states["orders-api"], states["orders-web"]));
    }

    [Fact]
    public async Task Should_Show_What_Changed_Between_Two_Audits_When_The_Scopes_Differ()
    {
        var before = await _host.RunAsync(Ct);
        using var client = _host.Client("viewer");
        var finding = (await GetAsync<Page<FindingView>>(client, AuditHost.Findings)).Items.First(static item => item.Repositories.SequenceEqual([Api]));
        using var reviewer = _host.Client("reviewer");
        using var triage = await AuditHost.PostAsync(
            reviewer, $"{AuditHost.Findings}/{finding.Id}/triage", new { status = "falsePositive", reason = "Synthetic.", expectedVersion = finding.Version }, "t", Ct);
        triage.EnsureSuccessStatusCode();
        var after = await _host.RunAsync(Ct, "orders-api");

        var comparison = await GetAsync<RunComparison>(client, $"{AuditHost.Runs}/{after}/comparison/{before}");

        Assert.Equal(Api, Assert.Single(comparison.Repositories).Repository);
        Assert.Equal(comparison.Repositories[0].BaseCommit, comparison.Repositories[0].Commit);
        Assert.Contains(RepositoryId.Parse("orders-web"), comparison.OnlyInBase);
        Assert.Empty(comparison.OnlyInRun);
        var changed = Assert.Single(comparison.Findings);
        Assert.Equal((finding.Id, FindingStatus.Open, FindingStatus.FalsePositive), (changed.Finding.Id, changed.Before, changed.After));
        Assert.Equal(comparison.BaseOpen - 1, comparison.Open);
        // What did not change is named too, without the finding a person has judged.
        Assert.Equal((comparison.Open, comparison.Open), (comparison.Remaining.Count, comparison.Remaining.First.Count));
        Assert.DoesNotContain(comparison.Remaining.First, item => item.Id == finding.Id);
        Assert.Empty(comparison.Links!.Added);
        Assert.Empty(comparison.Links.Removed);
        Assert.True(comparison.Links.NotCompared > 0);

        using var report = await client.GetAsync($"{AuditHost.Runs}/{after}/comparison/{before}/report", Ct);
        Assert.Equal(("text/markdown", "attachment"), (report.Content.Headers.ContentType!.MediaType, report.Content.Headers.ContentDisposition!.DispositionType));
        var markdown = await report.Content.ReadAsStringAsync(Ct);
        Assert.Contains("## Changed findings: 1\n", markdown, StringComparison.Ordinal);
        Assert.Contains($"## Still open findings: {comparison.Open}\n", markdown, StringComparison.Ordinal);

        // The wrong order, and a caller who does not see all of the first audit.
        using var reversed = await client.GetAsync($"{AuditHost.Runs}/{before}/comparison/{after}", Ct);
        Assert.Equal(HttpStatusCode.BadRequest, reversed.StatusCode);
        using var limited = _host.Client("api-only");
        foreach (var path in (string[])[string.Empty, "/report"])
        {
            using var hidden = await limited.GetAsync($"{AuditHost.Runs}/{after}/comparison/{before}{path}", Ct);
            Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
        }

        Assert.Equal([Api], (await GetAsync<TrendsView>(limited, Trends)).Repositories.Select(static item => item.Repository));
        using var foreign = await limited.GetAsync($"{Trends}?repository=orders-web", Ct);
        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
    }

    [Fact]
    public async Task Should_Keep_The_Numbers_And_Name_The_Missing_Report_When_Its_Time_Is_Over()
    {
        var run = await _host.RunAsync(Ct, "orders-api");
        await DoAsync(static database => database.Artifacts.ExecuteUpdateAsync(static row => row.SetProperty(static item => item.RemovedAt, DateTimeOffset.UtcNow), Ct));
        using var client = _host.Client("viewer");

        var details = await GetAsync<RunDetails>(client, $"{AuditHost.Runs}/{run}");
        Assert.Equal(3, details.Reports.Count);
        Assert.All(details.Reports, static item => Assert.True(item.Removed));
        Assert.Equal(PeriodCoverage.Complete, (await GetAsync<TrendsView>(client, $"{Trends}?repository=orders-api")).Repositories.Single().Current);

        var calls = await GetAsync<Page<ExecutionView>>(client, $"{AuditHost.Runs}/{run}/executions?limit=1");
        Assert.NotNull(calls.NextCursor);
        var next = await GetAsync<Page<ExecutionView>>(client, $"{AuditHost.Runs}/{run}/executions?limit=1&cursor={calls.NextCursor}");
        Assert.NotEqual(calls.Items[0].Id, next.Items[0].Id);
        Assert.Empty((await GetAsync<Page<ExecutionView>>(client, $"{AuditHost.Runs}/{run}/executions?failed=true")).Items);
    }

    private Task MoveBackAsync(string run, int days) => DoAsync(async database =>
    {
        var (id, moment) = (Guid.Parse(run), DateTimeOffset.UtcNow.AddDays(-days));
        await database.Runs.Where(row => row.Id == id).ExecuteUpdateAsync(row => row.SetProperty(static item => item.FinishedAt, moment), Ct);
        await database.FindingEvents.Where(row => row.RunId == id).ExecuteUpdateAsync(row => row.SetProperty(static item => item.At, moment), Ct);
        await database.Findings.ExecuteUpdateAsync(row => row.SetProperty(static item => item.FirstObservedAt, moment), Ct);
    });

    private async Task DoAsync(Func<AuditMeshDbContext, Task> action)
    {
        await using var scope = _host.Services.CreateAsyncScope();
        await action(scope.ServiceProvider.GetRequiredService<AuditMeshDbContext>());
    }

    private static async Task<T> GetAsync<T>(HttpClient client, string path) => (await client.GetFromJsonAsync<T>(path, AuditMeshJson.Options, Ct))!;
}
