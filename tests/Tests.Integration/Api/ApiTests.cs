using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Levante.AuditMesh.Application;
using Levante.AuditMesh.Application.Agents;
using Levante.AuditMesh.Application.Queries;
using Levante.AuditMesh.Application.Reports;
using Levante.AuditMesh.Application.Runs;
using Levante.AuditMesh.Domain.Findings;
using Levante.AuditMesh.Domain.Runs;
using Levante.AuditMesh.Persistence.Postgres;
using Levante.AuditMesh.Tests.Integration.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Levante.AuditMesh.Tests.Integration.Api;

public sealed class ApiTests(PostgresFixture postgres) : IAsyncLifetime
{
    private const string Runs = AuditHost.Runs;
    private const string Findings = AuditHost.Findings;
    private AuditHost _host = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => _host = await AuditHost.CreateAsync(postgres, Ct);

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    [Fact]
    public async Task Should_Give_The_Same_Results_As_The_Database_When_A_Run_Is_Read()
    {
        var id = await _host.RunAsync(Ct);
        using var client = _host.Client("viewer");

        var run = await GetAsync<RunDetails>(client, $"{Runs}/{id}");
        Assert.Equal((RunStatus.Succeeded, "operator"), (run.Run.Status, run.Run.RequestedBy));
        Assert.Equal(3, run.Snapshots.Count);
        await using var scope = _host.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<AuditMeshDbContext>();
        var stored = await database.Findings.OrderByDescending(static row => row.Id).ToListAsync(Ct);
        var findings = await GetAsync<Page<FindingView>>(client, Findings);
        Assert.Equal(stored.Select(static item => item.Id), findings.Items.Select(static item => item.Id));
        Assert.NotEmpty(stored);
        // No test was tried, so the source is all there is.
        Assert.All(findings.Items, static item => Assert.False(item.Reproduced));
        Assert.All(findings.Items, static item => Assert.All(item.Places!, place => Assert.Contains(place.Repository, item.Repositories)));
        var single = await GetAsync<FindingDetails>(client, $"{Findings}/{stored[0].Id}");
        Assert.Equal((false, single.Statement.Assumptions.Count), (single.Finding.Reproduced, single.Finding.Assumptions));
        Assert.Equal(single.Finding.Places, findings.Items[0].Places);
        Assert.NotEmpty(single.Finding.Places!);

        var report = await GetAsync<RunReport>(client, $"{Runs}/{id}/report");
        Assert.Equal(stored.Select(static item => item.Id).Order(), report.Findings.Select(static item => item.Finding.Id).Order());
        Assert.All(report.Findings, static item => Assert.Equal(FindingChange.New, item.Change));
        Assert.Null(report.Incomplete);
        Assert.Equal(JsonSerializer.Serialize(await GetAsync<CoverageView>(client, $"{Runs}/{id}/coverage"), AuditMeshJson.Options), JsonSerializer.Serialize(report.Coverage, AuditMeshJson.Options));
        Assert.Equal(await database.Units.CountAsync(row => row.Status == UnitStatus.Checked, Ct), report.Coverage.Units.Checked);
        Assert.Equal((1, 1), (report.Links.Current, report.Links.ConsumerOlder));

        // Every file of the manifest exists and has the promised content.
        Assert.Equal(report.Findings.Select(static item => item.Statement.Artifact).Distinct().Order(), report.Artifacts.Select(static item => item.Sha256));
        foreach (var item in report.Artifacts.Select(static item => (item.Sha256, Size: (long?)item.Size)).Concat(run.Reports.Select(static item => (item.Sha256, Size: (long?)null))))
        {
            using var file = await client.GetAsync($"/api/v1/workspaces/shop/artifacts/{item.Sha256}", Ct);
            var bytes = await file.Content.ReadAsByteArrayAsync(Ct);
            Assert.Equal(item.Sha256, Convert.ToHexStringLower(SHA256.HashData(bytes)));
            Assert.Equal(item.Size ?? bytes.Length, bytes.Length);
            Assert.Equal(("attachment", "nosniff"), (file.Content.Headers.ContentDisposition!.DispositionType, file.Headers.GetValues("X-Content-Type-Options").Single()));
        }

        var markdown = await client.GetStringAsync($"{Runs}/{id}/report?format=markdown", Ct);
        Assert.All(stored, item => Assert.Contains($"id `{item.Id}`", markdown));
        Assert.Contains("| fake | not reported | analyze |", markdown);

        // The provider reports no tokens. Nobody may turn that into a zero.
        var usage = await GetAsync<List<UsageView>>(client, $"{Runs}/{id}/usage");
        Assert.All(usage, static item => Assert.Equal((item.Calls, null, null, null), (item.CallsWithoutUsage, item.InputTokens, item.CachedInputTokens, item.OutputTokens)));
        Assert.Equal(await database.Executions.CountAsync(Ct), usage.Sum(static item => item.Calls));
    }

    [Fact]
    public async Task Should_Say_What_Was_Checked_And_Found_When_A_Run_Has_Gaps()
    {
        var complete = await _host.RunAsync(Ct);
        await _host.ApplyAsync(static settings => settings with { Limits = settings.Limits with { MaxUnits = 2 } }, Ct);
        var partial = await _host.RunAsync(Ct);
        using var client = _host.Client("viewer");

        var runs = (await GetAsync<Page<RunView>>(client, Runs)).Items;
        Assert.Equal([partial, complete], runs.Select(static run => run.Id.ToString()));
        foreach (var run in runs)
        {
            var coverage = await GetAsync<CoverageView>(client, $"{Runs}/{run.Id}/coverage");
            var units = coverage.Units;
            var found = (await GetAsync<Page<FindingView>>(client, $"{Findings}?run={run.Id}")).Items;
            Assert.Equal(new RunResults(units.Checked + units.Reused, units.Checked + units.Reused + units.Deferred + units.Failed + units.Planned, found.Count), run.Results);
            Assert.Equal(run.Results, (await GetAsync<RunDetails>(client, $"{Runs}/{run.Id}")).Run.Results);
            Assert.Equal(units.Deferred + units.Failed, coverage.Open.Sum(static item => item.Units));
            Assert.Equal((units.Checked, units.Deferred), (coverage.Profiles.Sum(static item => item.Units.Checked), coverage.Profiles.Sum(static item => item.Units.Deferred)));
            // The code has not changed, so the first audit has an answer for everything the second one left out.
            Assert.Equal(units.Deferred, coverage.Elsewhere);
            var report = await GetAsync<RunReport>(client, $"{Runs}/{run.Id}/report");
            Assert.Equal(report.Findings.Where(static item => item.Change != FindingChange.Resolved).Select(static item => item.Finding.Id).Order(), found.Select(static item => item.Id).Order());
        }

        var states = await GetAsync<List<RepositoryState>>(client, "/api/v1/workspaces/shop/repositories");
        Assert.All(states, static item => Assert.Equal(item.Last!.Units.Deferred, item.Last.Elsewhere));
        Assert.Contains(states, static item => item.Last!.Elsewhere > 0);
        Assert.NotEmpty((await GetAsync<Page<FindingView>>(client, $"{Findings}?run={complete}")).Items);
        var open = Assert.Single((await GetAsync<CoverageView>(client, $"{Runs}/{partial}/coverage")).Open);
        Assert.Equal((UnitStatus.Deferred, "The limit of 2 units (limits.maxUnits) is reached. The next audit begins with what was never checked."), (open.Status, open.Reason));
        Assert.Equal((await GetAsync<Page<UnitView>>(client, $"{Runs}/{partial}/units?status=deferred&limit=1")).Items[0].Key, open.Example);
        Assert.Empty((await GetAsync<Page<FindingView>>(client, $"{Findings}?run={Guid.NewGuid()}")).Items);
    }

    [Fact]
    public async Task Should_Say_Whether_A_File_Was_Checked()
    {
        var id = await _host.RunAsync(Ct);
        using var client = _host.Client("viewer");
        await using var scope = _host.Services.CreateAsyncScope();
        var units = await scope.ServiceProvider.GetRequiredService<AuditMeshDbContext>().Units.Where(row => row.RunId == Guid.Parse(id)).ToListAsync(Ct);
        var path = units.First(static unit => unit.Files.Count > 0).Files[0];

        var found = await FindAsync(path.ToUpperInvariant());

        Assert.Equal(units.Where(unit => unit.Files.Concat(unit.RelatedFiles).Contains(path)).Select(static unit => unit.Key).Order(StringComparer.Ordinal), found.Select(static unit => unit.Key));
        Assert.All(found, unit => Assert.Contains(path, unit.Matches!));
        Assert.All(found, static unit => Assert.Null(unit.CheckedBy));

        // A later audit without a result for the same content names the one that has it, but only to somebody who sees that one.
        var later = await _host.RunAsync(Ct, "orders-api");
        using var narrow = _host.Client("api-only");
        await scope.ServiceProvider.GetRequiredService<AuditMeshDbContext>().Units.Where(row => row.RunId == Guid.Parse(later))
            .ExecuteUpdateAsync(static set => set.SetProperty(static row => row.Status, UnitStatus.Deferred), Ct);
        var open = (await GetAsync<Page<UnitView>>(client, $"{Runs}/{later}/units?file=.cs")).Items;
        Assert.NotEmpty(open);
        Assert.All(open, unit => Assert.Equal(id, unit.CheckedBy!.RunId.ToString()));
        Assert.All((await GetAsync<Page<UnitView>>(narrow, $"{Runs}/{later}/units?file=.cs")).Items, static unit => Assert.Null(unit.CheckedBy));
        // The text is not a pattern.
        Assert.Empty(await FindAsync("%"));
        Assert.Empty(await FindAsync("absent/file.cs"));
        Assert.All((await GetAsync<Page<UnitView>>(client, $"{Runs}/{id}/units")).Items, static unit => Assert.Null(unit.Matches));
        using var refused = await client.GetAsync($"{Runs}/{id}/units?file={new string('a', 301)}", Ct);
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);

        async Task<IReadOnlyList<UnitView>> FindAsync(string file) => (await GetAsync<Page<UnitView>>(client, $"{Runs}/{id}/units?file={Uri.EscapeDataString(file)}")).Items;
    }

    [Fact]
    public async Task Should_Say_How_Far_A_Run_Is_And_What_It_Waits_For()
    {
        var first = Guid.Parse(await _host.RunAsync(Ct));
        using var client = _host.Client("viewer");
        using var narrow = _host.Client("api-only");
        var done = await GetAsync<RunDetails>(client, $"{Runs}/{first}");
        Assert.Null(done.Waiting);
        Assert.Equal([RunStage.Acquire, RunStage.Plan, RunStage.Analyze, RunStage.Verify, RunStage.Reconcile, RunStage.Report], done.Stages.Select(static item => item.Stage));
        await using var scope = _host.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<AuditMeshDbContext>();
        Assert.Equal(await database.Tasks.CountAsync(row => row.RunId == first && row.Stage == RunStage.Analyze, Ct), done.Stages[2].Completed);

        using var request = new HttpRequestMessage(HttpMethod.Post, Runs) { Content = JsonContent.Create(new { mode = "full", repositories = (string[])["orders-api"] }) };
        request.Headers.Add("Idempotency-Key", "waiting");
        using var answer = await narrow.SendAsync(request, Ct);
        var second = (await answer.Content.ReadFromJsonAsync<RunReference>(AuditMeshJson.Options, Ct))!.Id;
        var waiting = await GetAsync<RunDetails>(narrow, $"{Runs}/{second}");
        Assert.Equal(new WaitView(WaitReason.Worker), waiting.Waiting);
        Assert.Equal(new StageView(RunStage.Acquire, 1, 0, 0, 0, 0, 0), waiting.Stages[0]);

        // The other run has repositories this caller may not see, so its id stays hidden.
        await database.Runs.Where(row => row.Id == first).ExecuteUpdateAsync(static set => set.SetProperty(static row => row.Status, RunStatus.Running), Ct);
        Assert.Equal(new WaitView(WaitReason.AnotherRun, first), (await GetAsync<RunDetails>(client, $"{Runs}/{second}")).Waiting);
        Assert.Equal(new WaitView(WaitReason.AnotherRun), (await GetAsync<RunDetails>(narrow, $"{Runs}/{second}")).Waiting);

        var until = DateTimeOffset.UtcNow.AddHours(1);
        await database.Tasks.Where(row => row.RunId == second).ExecuteUpdateAsync(set => set.SetProperty(static row => row.AvailableAt, until), Ct);
        var later = (await GetAsync<RunDetails>(client, $"{Runs}/{second}")).Waiting!;
        Assert.Equal(WaitReason.Time, later.Reason);
        Assert.Equal(until, later.Until!.Value, TimeSpan.FromMilliseconds(1));

        await database.Tasks.Where(row => row.RunId == second).ExecuteUpdateAsync(
            set => set.SetProperty(static row => row.Status, AuditTaskStatus.Leased).SetProperty(static row => row.LeaseOwner, "worker").SetProperty(static row => row.LeaseExpiresAt, until), Ct);
        Assert.Null((await GetAsync<RunDetails>(client, $"{Runs}/{second}")).Waiting);
    }

    [Fact]
    public async Task Should_Show_Undecided_Statements_When_The_Caller_May_See_The_Run()
    {
        var id = await _host.RunAsync(Ct);
        await using (var scope = _host.Services.CreateAsyncScope())
        {
            var rows = scope.ServiceProvider.GetRequiredService<AuditMeshDbContext>().Candidates;
            var first = await rows.OrderBy(static row => row.Id).Select(static row => row.Id).FirstAsync(Ct);
            await rows.Where(row => row.Id == first).ExecuteUpdateAsync(
                static row => row.SetProperty(static item => item.Status, CandidateStatus.Inconclusive).SetProperty(static item => item.Reason, "The caller is not shown."), Ct);
        }

        using var client = _host.Client("viewer");
        var undecided = Assert.Single((await GetAsync<Page<RunStatementView>>(client, $"{Runs}/{id}/statements?status=inconclusive")).Items);
        Assert.Equal((CandidateStatus.Inconclusive, "The caller is not shown."), (undecided.Status, undecided.Reason));
        Assert.NotEmpty(undecided.Title);
        Assert.NotEmpty(undecided.Places);
        var evidence = await GetAsync<EvidenceFile>(client, $"{Runs}/{id}/statements/{undecided.Id}/evidence");
        Assert.Contains(evidence.Places, place => undecided.Places.Contains(place.Anchor) && place.Excerpt.Length > 0);
        var all = (await GetAsync<Page<RunStatementView>>(client, $"{Runs}/{id}/statements")).Items;
        var counts = (await GetAsync<CoverageView>(client, $"{Runs}/{id}/coverage")).Candidates;
        Assert.Equal(counts.Confirmed + counts.Inconclusive + counts.Refuted + counts.Rejected + counts.Pending + counts.Gone, all.Count);

        foreach (var name in (string[])["api-only", "stranger"])
        {
            using var other = _host.Client(name);
            using var response = await other.GetAsync($"{Runs}/{id}/statements", Ct);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            using var code = await other.GetAsync($"{Runs}/{id}/statements/{undecided.Id}/evidence", Ct);
            Assert.Equal(HttpStatusCode.NotFound, code.StatusCode);
        }
    }

    [Fact]
    public async Task Should_Not_Show_Secrets_Or_Paths_Of_The_Server_When_Everything_Is_Read()
    {
        await File.WriteAllTextAsync(
            Path.Combine(_host.Repository("orders-api"), "src/Orders.Api/StockCounter.cs"),
            "// Password = \"synthetic-canary-2\"\n" + await File.ReadAllTextAsync(Path.Combine(_host.Repository("orders-api"), "src/Orders.Api/StockCounter.cs"), Ct), Ct);
        await Tests.Fixtures.SyntheticRepository.GitAsync(_host.Repository("orders-api"), Ct, "commit", "--quiet", "--no-gpg-sign", "-am", "canary");
        var id = await _host.RunAsync(Ct);
        using var client = _host.Client("viewer");
        var finding = (await GetAsync<Page<FindingView>>(client, Findings)).Items[0].Id;

        StringBuilder all = new();
        foreach (var path in (string[])[
            "/api/v1/workspaces", "/api/v1/workspaces/shop", "/api/v1/workspaces/shop/settings", "/api/v1/providers", Runs, $"{Runs}/{id}", $"{Runs}/{id}/tasks", $"{Runs}/{id}/units", $"{Runs}/{id}/coverage", $"{Runs}/{id}/statements",
            $"{Runs}/{id}/usage", $"{Runs}/{id}/context", $"{Runs}/{id}/graph", $"{Runs}/{id}/report", $"{Runs}/{id}/report?format=markdown", Findings, $"{Findings}/{finding}"])
        {
            all.Append(await client.GetStringAsync(path, Ct));
        }

        foreach (var artifact in (await GetAsync<RunReport>(client, $"{Runs}/{id}/report")).Artifacts)
        {
            all.Append(await client.GetStringAsync($"/api/v1/workspaces/shop/artifacts/{artifact.Sha256}", Ct));
        }

        Assert.DoesNotContain("canary-", all.ToString().Replace("synthetic-canary-label", string.Empty, StringComparison.Ordinal));
        Assert.DoesNotContain(Path.GetDirectoryName(_host.Repository("x"))!, all.ToString());
    }

    [Fact]
    public async Task Should_Refuse_When_A_List_Is_Asked_Out_Of_Bounds()
    {
        using var client = _host.Client("viewer");
        foreach (var query in (string[])["?limit=0", "?limit=201", "?limit=many", "?cursor=%25%25", "?cursor=bm90LWFuLWlk", "?status=unheard", "?status=1", "?repository=../etc", "?text=", $"?text={new string('a', 101)}", "?sort=risk", "?sort=severity&cursor=bm90LWFuLWlk"])
        {
            using var response = await client.GetAsync(Findings + query, Ct);

            Assert.True(response.StatusCode == HttpStatusCode.BadRequest, query);
            Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        }
    }

    [Fact]
    public async Task Should_Find_And_Sort_When_A_Person_Looks_For_A_Finding()
    {
        await _host.RunAsync(Ct);
        using var client = _host.Client("viewer");
        var all = (await GetAsync<Page<FindingView>>(client, Findings)).Items;
        var ids = all.Select(static item => item.Id).ToList();
        Assert.True(ids.Count >= 3);
        await using (var scope = _host.Services.CreateAsyncScope())
        {
            var rows = scope.ServiceProvider.GetRequiredService<AuditMeshDbContext>().Findings;
            var (newest, middle, oldest) = (ids[0], ids[1], ids[^1]);
            await rows.Where(row => row.Id == newest).ExecuteUpdateAsync(static row => row.SetProperty(static item => item.Severity, Severity.Low).SetProperty(static item => item.Title, "100% of A_B"), Ct);
            await rows.Where(row => row.Id == middle).ExecuteUpdateAsync(static row => row.SetProperty(static item => item.Severity, Severity.High), Ct);
            await rows.Where(row => row.Id == oldest).ExecuteUpdateAsync(static row => row.SetProperty(static item => item.Severity, Severity.Critical), Ct);
        }

        var sorted = (await GetAsync<Page<FindingView>>(client, $"{Findings}?sort=severity")).Items;
        Assert.Equal([ids[^1], ids[1], .. ids[2..^1], ids[0]], sorted.Select(static item => item.Id));
        List<Guid> seen = [];
        string? cursor = null;
        do
        {
            var page = await GetAsync<Page<FindingView>>(client, $"{Findings}?sort=severity&limit=1&cursor={cursor}");
            seen.AddRange(page.Items.Select(static item => item.Id));
            cursor = page.NextCursor;
        }
        while (cursor is not null);
        Assert.Equal(sorted.Select(static item => item.Id), seen);

        Assert.Equal([ids[0]], await FindAsync("100% OF a_b"));
        // Signs with a meaning in a pattern are only signs.
        Assert.Empty(await FindAsync("100_"));
        Assert.Empty(await FindAsync("A%B"));
        Assert.Empty(await FindAsync("\\"));
        Assert.Equal(all.Where(static item => item.Rule.Contains("contract", StringComparison.Ordinal)).Select(static item => item.Id), await FindAsync("Contract."));

        async Task<IEnumerable<Guid>> FindAsync(string text) =>
            (await GetAsync<Page<FindingView>>(client, $"{Findings}?text={Uri.EscapeDataString(text)}")).Items.Select(static item => item.Id);
    }

    [Fact]
    public async Task Should_Show_Attempts_And_The_Budget_When_A_Run_Is_Read()
    {
        var id = await _host.RunAsync(Ct);
        var other = await _host.RunAsync(Ct);
        using var client = _host.Client("viewer");
        var task = (await GetAsync<Page<TaskView>>(client, $"{Runs}/{id}/tasks")).Items[0];
        await using (var scope = _host.Services.CreateAsyncScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<AuditMeshDbContext>();
            database.Add(new TaskAttempt { TaskId = task.Id, Fencing = 7, Worker = "worker-with-a-private-name", StartedAt = TestData.Now, FinishedAt = TestData.Now.AddSeconds(2), Outcome = AuditTaskStatus.Pending, Error = "The provider does not answer." });
            await database.SaveChangesAsync(Ct);
        }

        var path = $"{Runs}/{id}/tasks/{task.Id}/attempts";
        var attempts = (await GetAsync<Page<AttemptView>>(client, path)).Items;
        Assert.Equal([new AttemptView(7, TestData.Now, TestData.Now.AddSeconds(2), AuditTaskStatus.Pending, "The provider does not answer."), attempts[^1]], attempts);
        Assert.Equal((1, AuditTaskStatus.Completed), (attempts[^1].Number, attempts[^1].Outcome));
        Assert.DoesNotContain("private-name", await client.GetStringAsync(path, Ct), StringComparison.Ordinal);
        var first = await GetAsync<Page<AttemptView>>(client, $"{path}?limit=1");
        Assert.Equal(1, Assert.Single((await GetAsync<Page<AttemptView>>(client, $"{path}?limit=1&cursor={first.NextCursor}")).Items).Number);
        // The task belongs to another run.
        Assert.Empty((await GetAsync<Page<AttemptView>>(client, $"{Runs}/{other}/tasks/{task.Id}/attempts")).Items);

        var budget = (await GetAsync<RunDetails>(client, $"{Runs}/{id}")).Budget;
        var calls = (await GetAsync<List<UsageView>>(client, $"{Runs}/{id}/usage")).Sum(static item => item.Calls);
        Assert.Equal(("fake", calls, 300, 0, 3_000_000), (budget.Agent.Provider, budget.Calls, budget.MaxCalls, budget.CountedTokens, budget.MaxTokens));
    }

    [Fact]
    public async Task Should_Visit_Every_Item_Once_When_Pages_Are_Followed()
    {
        var id = await _host.RunAsync(Ct);
        using var client = _host.Client("viewer");

        await FollowAsync<FindingView>(Findings, static item => item.Id.ToString());
        await FollowAsync<TaskView>($"{Runs}/{id}/tasks", static item => item.Id.ToString());
        await FollowAsync<UnitView>($"{Runs}/{id}/units", static item => item.Key);
        var high = await GetAsync<Page<FindingView>>(client, $"{Findings}?severity=critical&severity=info&status=open");
        Assert.Empty(high.Items);
        Assert.NotEmpty((await GetAsync<Page<FindingView>>(client, $"{Findings}?repository=orders-web&rule=contract.response-nullability&severity=medium")).Items);

        async Task FollowAsync<T>(string path, Func<T, string> key)
        {
            var all = (await GetAsync<Page<T>>(client, path + "?limit=200")).Items.Select(key).ToList();
            List<string> seen = [];
            string? cursor = null;
            do
            {
                var page = await GetAsync<Page<T>>(client, $"{path}?limit=2&cursor={cursor}");
                Assert.InRange(page.Items.Count, 1, 2);
                seen.AddRange(page.Items.Select(key));
                cursor = page.NextCursor;
            }
            while (cursor is not null);

            Assert.True(all.Count > 2);
            Assert.Equal(all, seen);
        }
    }

    [Fact]
    public async Task Should_Start_Once_When_The_Request_Is_Repeated()
    {
        using var client = _host.Client("operator");
        var body = new { mode = "full", repositories = (string[])["orders-api"] };

        using var first = await AuditHost.PostAsync(client, Runs, body, "one", Ct);
        using var second = await AuditHost.PostAsync(client, Runs, body, "one", Ct);
        using var other = await AuditHost.PostAsync(client, Runs, new { mode = "incremental" }, "one", Ct);
        using var missing = await AuditHost.PostAsync(client, Runs, body, null, Ct);
        using var unknown = await AuditHost.PostAsync(client, Runs, new { mode = "full", model = "x" }, "two", Ct);

        Assert.Equal(
            [HttpStatusCode.Accepted, HttpStatusCode.Accepted, HttpStatusCode.Conflict, HttpStatusCode.BadRequest, HttpStatusCode.BadRequest],
            new[] { first, second, other, missing, unknown }.Select(static item => item.StatusCode));
        Assert.Equal(await first.Content.ReadAsStringAsync(Ct), await second.Content.ReadAsStringAsync(Ct));
        var id = Assert.Single((await GetAsync<Page<RunView>>(client, Runs + "?status=queued")).Items).Id;
        Assert.Equal($"{Runs}/{id}", first.Headers.Location!.ToString());

        using var cancelled = await AuditHost.PostAsync(client, $"{Runs}/{id}/cancel", null, "three", Ct);
        Assert.Equal(HttpStatusCode.OK, cancelled.StatusCode);
        var stopped = (await GetAsync<RunDetails>(client, $"{Runs}/{id}")).Run;
        Assert.Equal((RunStatus.Cancelled, "operator"), (stopped.Status, stopped.CancelledBy));
    }

    [Fact]
    public async Task Should_Keep_The_First_Decision_When_Two_People_Decide_On_The_Same_Version()
    {
        await _host.RunAsync(Ct, "orders-api");
        using var client = _host.Client("reviewer");
        var finding = (await GetAsync<Page<FindingView>>(client, Findings)).Items[0];
        var path = $"{Findings}/{finding.Id}/triage";

        using var first = await AuditHost.PostAsync(client, path, new { status = "falsePositive", reason = "The lock is outside.", expectedVersion = finding.Version }, "a", Ct);
        using var second = await AuditHost.PostAsync(client, path, new { status = "acceptedRisk", reason = "Rare.", expectedVersion = finding.Version }, "b", Ct);
        using var invalid = await AuditHost.PostAsync(client, path, new { status = "resolved", reason = "Fixed.", expectedVersion = finding.Version + 1 }, "c", Ct);

        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.PreconditionFailed, HttpStatusCode.BadRequest], new[] { first, second, invalid }.Select(static item => item.StatusCode));
        var details = await GetAsync<FindingDetails>(client, $"{Findings}/{finding.Id}");
        Assert.Equal((FindingStatus.FalsePositive, finding.Version + 1), (details.Finding.Status, details.Finding.Version));
        Assert.Equal(("reviewer", "The lock is outside."), (details.History[^1].Actor, details.History[^1].Reason));
    }

    [Fact]
    public async Task Should_Stay_Open_With_A_Decision_When_A_Person_Agrees_With_A_Finding()
    {
        await _host.RunAsync(Ct, "orders-api");
        using var client = _host.Client("reviewer");
        var before = (await GetAsync<Page<FindingView>>(client, $"{Findings}?decided=false")).Items;
        var finding = before[0];
        Assert.All(before, static item => Assert.Null(item.Decision));
        Assert.Empty((await GetAsync<Page<FindingView>>(client, $"{Findings}?decided=true")).Items);

        using var agreed = await AuditHost.PostAsync(client, $"{Findings}/{finding.Id}/triage", new { status = "open", reason = "We repair it.", expectedVersion = finding.Version }, "a", Ct);

        Assert.Equal(HttpStatusCode.OK, agreed.StatusCode);
        var decided = Assert.Single((await GetAsync<Page<FindingView>>(client, $"{Findings}?decided=true")).Items);
        Assert.Equal((finding.Id, FindingStatus.Open, "reviewer"), (decided.Id, decided.Status, decided.Decision?.Actor));
        Assert.Equal(decided.Decision, (await GetAsync<FindingDetails>(client, $"{Findings}/{finding.Id}")).Finding.Decision);
        Assert.Equal(before.Count - 1, (await GetAsync<OverviewView>(client, "/api/v1/workspaces/shop/overview")).Undecided);
        Assert.Equal(DecisionKind.Defect, decided.Decision!.Kind);
        // Another audit confirms the defect and does not take the word of the person away.
        await _host.RunAsync(Ct, "orders-api");
        var kept = Assert.Single((await GetAsync<Page<FindingView>>(client, $"{Findings}?decided=true")).Items);
        Assert.Equal((finding.Id, DecisionKind.Defect), (kept.Id, kept.Decision!.Kind));

        // Taking an accepted risk back is another decision, although the finding is open as well.
        await DecideAsync("acceptedRisk");
        await DecideAsync("open");
        var details = await GetAsync<FindingDetails>(client, $"{Findings}/{finding.Id}");
        Assert.Equal(DecisionKind.Reopened, details.Finding.Decision!.Kind);
        Assert.Equal([null, DecisionKind.Defect, DecisionKind.AcceptedRisk, DecisionKind.Reopened], details.History.Select(static item => item.Decision));
        Assert.NotNull(details.ConfirmedBy);

        async Task DecideAsync(string status)
        {
            var version = (await GetAsync<FindingDetails>(client, $"{Findings}/{finding.Id}")).Finding.Version;
            using var answer = await AuditHost.PostAsync(client, $"{Findings}/{finding.Id}/triage", new { status, reason = "Synthetic.", expectedVersion = version }, status, Ct);
            answer.EnsureSuccessStatusCode();
        }
    }

    [Fact]
    public async Task Should_Answer_Like_For_A_Missing_Object_When_The_Caller_May_Not_See_It()
    {
        var id = await _host.RunAsync(Ct);
        using var viewer = _host.Client("viewer");
        var contract = (await GetAsync<Page<FindingView>>(viewer, $"{Findings}?repository=orders-web&rule=contract.response-nullability")).Items.Single();
        var report = (await GetAsync<RunDetails>(viewer, $"{Runs}/{id}")).Reports[0].Sha256;
        string[] hidden = [$"{Runs}/{id}", $"{Runs}/{id}/report", $"{Runs}/{id}/tasks", $"{Runs}/{id}/tasks/{id}/attempts", $"{Findings}/{contract.Id}", $"/api/v1/workspaces/shop/artifacts/{report}", $"{Findings}?repository=orders-web"];

        foreach (var name in (string[])["api-only", "stranger"])
        {
            using var client = _host.Client(name);
            foreach (var path in hidden)
            {
                using var response = await client.GetAsync(path, Ct);
                Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            }
        }

        using var limited = _host.Client("api-only");
        Assert.Empty((await GetAsync<Page<RunView>>(limited, Runs)).Items);
        var visible = (await GetAsync<Page<FindingView>>(limited, Findings)).Items;
        Assert.NotEmpty(visible);
        Assert.All(visible, static item => Assert.Equal(["orders-api"], item.Repositories.Select(static id => id.Value)));
        var workspace = await limited.GetStringAsync("/api/v1/workspaces/shop", Ct);
        Assert.DoesNotContain("orders-web", workspace);
        Assert.DoesNotContain("orders-web", await limited.GetStringAsync($"{Runs}/{id}/graph", Ct));
        using var whole = await AuditHost.PostAsync(limited, Runs, new { mode = "full" }, "x", Ct);
        using var denied = await AuditHost.PostAsync(viewer, Runs, new { mode = "full" }, "x", Ct);
        Assert.Equal((HttpStatusCode.Forbidden, HttpStatusCode.Forbidden), (whole.StatusCode, denied.StatusCode));
    }

    [Fact]
    public async Task Should_Pause_The_Schedule_When_The_Version_Is_Current()
    {
        using var client = _host.Client("operator");
        const string path = "/api/v1/workspaces/shop/schedules/nightly/pause";

        using var paused = await AuditHost.PostAsync(client, path, new { paused = true, expectedVersion = 1 }, "p", Ct);
        using var stale = await AuditHost.PostAsync(client, path, new { paused = false, expectedVersion = 1 }, "q", Ct);

        Assert.Equal((HttpStatusCode.OK, HttpStatusCode.PreconditionFailed), (paused.StatusCode, stale.StatusCode));
        Assert.True(Assert.Single((await GetAsync<WorkspaceView>(client, "/api/v1/workspaces/shop")).Schedules).Paused);
    }

    private static async Task<T> GetAsync<T>(HttpClient client, string path) => (await client.GetFromJsonAsync<T>(path, AuditMeshJson.Options, Ct))!;
}
