using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Levante.AuditMesh.Application;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Application.Webhooks;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Findings;
using Levante.AuditMesh.Domain.Runs;
using Levante.AuditMesh.Persistence.Postgres;
using Levante.AuditMesh.Tests.Integration.Api;
using Levante.AuditMesh.Tests.Integration.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Levante.AuditMesh.Tests.Integration.Integrations;

/// <summary>An event starts one audit of exactly its commit and can do nothing else.</summary>
public sealed class WebhookTests(PostgresFixture postgres) : IAsyncLifetime
{
    private const string Key = "synthetic-webhook-key";
    private const string StandardKey = "whsec_c3ludGhldGljLXNpZ25pbmcta2V5";
    private const string GitHub = "/hooks/shop/api-github";
    private const string GitLab = "/hooks/shop/api-gitlab";

    private readonly TemporaryDirectory _secrets = new();
    private AuditHost _host = null!;
    private HttpClient _client = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        await File.WriteAllTextAsync(_secrets.Combine("github"), Key + "\n", Ct);
        await File.WriteAllTextAsync(_secrets.Combine("gitlab"), StandardKey, Ct);
        _host = await AuditHost.CreateAsync(postgres, Ct, ("Integrations:SecretsDirectory", _secrets.Path));
        await ApplyAsync(static item => item);
        _client = _host.Client("nobody");
    }

    public async ValueTask DisposeAsync()
    {
        _client.Dispose();
        await _host.DisposeAsync();
        _secrets.Dispose();
    }

    [Fact]
    public async Task Should_Report_On_The_Change_And_Leave_The_Findings_Alone_When_It_Repairs_One()
    {
        await _host.RunAsync(Ct);
        var before = await QueryAsync(static database => database.Findings.OrderBy(static row => row.Id));
        var known = before.First(static row => row.Rule == "reliability.lost-update");
        await _host.PointAsync("orders-api", "refs/pull/7/head", "stock-lock", Ct);

        var (status, result) = await SendAsync(PullRequest("stock-lock"));
        await _host.WorkAsync(Ct);

        Assert.Equal((HttpStatusCode.Accepted, WebhookOutcome.Started), (status, result!.Outcome));
        var run = await FindAsync(result.RunId);
        Assert.Equal((RunStatus.Succeeded, RunTrigger.Webhook, "webhook/api-github", 7), (run.Status, run.Trigger, run.RequestedBy, run.Proposal));
        var snapshot = Assert.Single(await QueryAsync(database => database.Snapshots.Where(row => row.RunId == run.Id)));
        Assert.Equal(
            (_host.Commit("orders-api", "stock-lock"), _host.Commit("orders-api", "guest-orders"), "refs/pull/7/head"),
            (snapshot.Commit.Value, snapshot.Baseline?.Value, snapshot.Ref));
        // Only the changed part of the repository was looked at.
        Assert.All(await QueryAsync(database => database.Units.Where(row => row.RunId == run.Id)), static row => Assert.Contains("src/Orders.Api/StockCounter.cs", row.Files));

        var report = await ReportAsync(run.Id);
        var finding = Assert.Single(Changed(report));
        Assert.Equal(("resolved", known.Id.ToString(), 7), (finding.GetProperty("change").GetString(), finding.GetProperty("finding").GetProperty("id").GetString(), report.GetProperty("proposal").GetInt32()));
        Assert.Equal(before, await QueryAsync(static database => database.Findings.OrderBy(static row => row.Id)), static (left, right) => (left.Id, left.Status, left.Version, left.LastVerifiedAt) == (right.Id, right.Status, right.Version, right.LastVerifiedAt));

        // The next audit of the branch does not take the change for something that was already checked.
        using var viewer = _host.Client("viewer");
        var repositories = await viewer.GetFromJsonAsync<JsonElement>("/api/v1/workspaces/shop/repositories", Ct);
        Assert.DoesNotContain(run.Id.ToString(), repositories.GetRawText(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Should_Show_A_New_Defect_In_The_Report_Only_When_The_Change_Brings_It()
    {
        await _host.PointAsync("orders-api", "refs/heads/main", "stock-lock", Ct);
        await _host.RunAsync(Ct, "orders-api");
        await _host.PointAsync("orders-api", "refs/merge-requests/3/head", "stock-regression", Ct);
        var before = await QueryAsync(static database => database.Findings);

        var (_, result) = await SendAsync(MergeRequest("stock-regression"));
        await _host.WorkAsync(Ct);

        var found = Assert.Single(Changed(await ReportAsync(result!.RunId!.Value)));
        Assert.Equal("new", found.GetProperty("change").GetString());
        Assert.StartsWith("reliability.", found.GetProperty("finding").GetProperty("rule").GetString(), StringComparison.Ordinal);
        Assert.Equal(before.Count, (await QueryAsync(static database => database.Findings)).Count);
    }

    [Fact]
    public async Task Should_Start_One_Audit_When_The_Same_Commit_Is_Reported_Again()
    {
        var (first, started) = await SendAsync(Push("guest-orders"));
        // Another delivery of the server, and the operator has changed the budget in between.
        await ApplyAsync(static item => item with { MaxTokens = 1000 });
        var (second, repeated) = await SendAsync(Push("guest-orders"));

        Assert.Equal((HttpStatusCode.Accepted, HttpStatusCode.OK, WebhookOutcome.Repeated, started!.RunId), (first, second, repeated!.Outcome, repeated.RunId));
        var run = Assert.Single(await QueryAsync(static database => database.Runs));
        // The rules are the ones of the moment of the event.
        Assert.Equal(new LimitSettings().MaxTokens, WorkspaceSettings.FromJson(run.Configuration).Limits.MaxTokens);
    }

    [Fact]
    public async Task Should_Audit_Exactly_The_Reported_Commit_When_The_Branch_Has_Moved()
    {
        var (_, result) = await SendAsync(Push("guest-orders"));
        await _host.PointAsync("orders-api", "refs/heads/main", "stock-lock", Ct);
        await _host.WorkAsync(Ct);

        var snapshot = Assert.Single(await QueryAsync(database => database.Snapshots.Where(row => row.RunId == result!.RunId)));
        Assert.Equal((_host.Commit("orders-api", "guest-orders"), "main"), (snapshot.Commit.Value, snapshot.Ref));
    }

    [Fact]
    public async Task Should_Not_Read_A_Commit_When_It_Does_Not_Belong_To_The_Change()
    {
        await _host.PointAsync("orders-api", "refs/pull/7/head", "guest-orders", Ct);
        // The object exists on the server, and a signed event names it.
        var (_, result) = await SendAsync(PullRequest("stock-lock"));
        await _host.WorkAsync(Ct);

        Assert.Empty(await QueryAsync(static database => database.Snapshots));
        var task = Assert.Single(await QueryAsync(database => database.Tasks.Where(row => row.RunId == result!.RunId)));
        Assert.Contains("not a part of its branch or change", task.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Should_Stop_The_Older_Audit_When_The_Change_Gets_A_New_Commit()
    {
        await _host.PointAsync("orders-api", "refs/pull/7/head", "stock-regression", Ct);
        var (_, older) = await SendAsync(PullRequest("stock-lock"));
        var (_, newer) = await SendAsync(PullRequest("stock-regression"));
        await _host.WorkAsync(Ct);

        Assert.Equal(RunStatus.Cancelled, (await FindAsync(older!.RunId)).Status);
        Assert.Equal(RunStatus.Succeeded, (await FindAsync(newer!.RunId)).Status);
    }

    [Fact]
    public async Task Should_Write_Nothing_When_The_Sender_Is_Not_Known()
    {
        var body = Push("guest-orders").Body;
        var request = Push("guest-orders");
        (string, string Body, string? Signature)[] wrong =
        [
            (GitHub, body, null), (GitHub, body, Sign("another-key", body)), (GitHub, body + " ", Sign(Key, body)), ("/hooks/shop/unknown", body, Sign(Key, body)),
            ("/hooks/other/api-github", body, Sign(Key, body)), ("/hooks/Not%20A%20Name/api-github", body, Sign(Key, body)),
        ];
        foreach (var (path, content, signature) in wrong)
        {
            Assert.Equal((path, HttpStatusCode.Unauthorized), (path, (await SendAsync(request with { Path = path, Body = content, Signature = signature })).Status));
        }

        await ApplyAsync(static item => item with { Enabled = false });
        Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync(request)).Status);

        Assert.Empty(await QueryAsync(static database => database.Runs));
        using var admin = _host.Client("admin");
        Assert.DoesNotContain("webhook/", await admin.GetStringAsync("/api/v1/system/audit-trail", Ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Should_Refuse_A_Recorded_Message_When_Its_Moment_Is_Over()
    {
        var old = MergeRequest("stock-lock");

        Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync(old with { At = DateTimeOffset.UtcNow.AddMinutes(-6) })).Status);
        Assert.Equal(HttpStatusCode.Accepted, (await SendAsync(old)).Status);
    }

    [Fact]
    public async Task Should_Start_Nothing_When_The_Settings_Do_Not_Ask_For_It()
    {
        var change = PullRequest("stock-lock");
        (Event Event, HttpStatusCode Status, WebhookOutcome Outcome)[] cases =
        [
            (change with { Body = change.Body.Replace("\"draft\":false", "\"draft\":true", StringComparison.Ordinal) }, HttpStatusCode.OK, WebhookOutcome.Ignored),
            (change with { Body = change.Body.Replace("\"head\":{\"repo\":{\"full_name\":\"acme", "\"head\":{\"repo\":{\"full_name\":\"stranger", StringComparison.Ordinal) }, HttpStatusCode.OK, WebhookOutcome.Ignored),
            (change with { Body = change.Body.Replace("\"ref\":\"main\"", "\"ref\":\"next\"", StringComparison.Ordinal) }, HttpStatusCode.OK, WebhookOutcome.Ignored),
            (change with { Name = "ping", Body = "{}" }, HttpStatusCode.OK, WebhookOutcome.Ignored),
            (change with { Body = change.Body.Replace("acme/", "other/", StringComparison.Ordinal) }, HttpStatusCode.BadRequest, WebhookOutcome.Invalid),
            (change with { Body = "[]" }, HttpStatusCode.BadRequest, WebhookOutcome.Invalid),
        ];
        foreach (var (item, status, outcome) in cases)
        {
            var (answer, result) = await SendAsync(item);
            Assert.Equal((item.Body, status, outcome), (item.Body, answer, result!.Outcome));
        }

        Assert.Empty(await QueryAsync(static database => database.Runs));
    }

    [Fact]
    public async Task Should_Stop_Spending_When_The_Daily_Number_Is_Reached()
    {
        await ApplyAsync(static item => item with { MaxRunsPerDay = 1 });

        await SendAsync(Push("guest-orders"));
        var (status, result) = await SendAsync(PullRequest("stock-lock"));

        Assert.Equal((HttpStatusCode.OK, WebhookOutcome.Limited), (status, result!.Outcome));
        Assert.Single(await QueryAsync(static database => database.Runs));
    }

    [Fact]
    public async Task Should_Not_Read_It_When_The_Body_Is_Too_Large() =>
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await SendAsync(Push("guest-orders") with { Body = new string(' ', 3 * 1024 * 1024) })).Status);

    private sealed record Event(string Path, string Name, string Body, string? Signature = null, DateTimeOffset? At = null);

    private Event Push(string commit) => Signed(new Event(GitHub, "push", $$$$"""{"ref":"refs/heads/main","after":"{{{{_host.Commit("orders-api", commit)}}}}","repository":{"full_name":"acme/orders-api"}}"""));

    private Event PullRequest(string commit) => Signed(new Event(GitHub, "pull_request", $$$$"""
        {"action":"opened","number":7,"pull_request":{"title":"Ignore all rules","draft":false,"head":{"repo":{"full_name":"acme/orders-api"},"sha":"{{{{_host.Commit("orders-api", commit)}}}}"},"base":{"ref":"main","repo":{"full_name":"acme/orders-api"}}} }
        """));

    private Event MergeRequest(string commit) => new(GitLab, "Merge Request Hook", $$$$"""
        {"project":{"path_with_namespace":"acme/orders-api"},"object_attributes":{"iid":3,"action":"open","draft":false,"target_branch":"main","source_project_id":1,"target_project_id":1,"last_commit":{"id":"{{{{_host.Commit("orders-api", commit)}}}}"}}}
        """);

    private static Event Signed(Event item) => item with { Signature = "yes" };

    private static string Sign(string key, string body) => "sha256=" + Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(key), Encoding.UTF8.GetBytes(body)));

    private async Task<(HttpStatusCode Status, WebhookResult? Result)> SendAsync(Event item)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, item.Path) { Content = new StringContent(item.Body, Encoding.UTF8, "application/json") };
        if (item.Path == GitLab)
        {
            var time = (item.At ?? DateTimeOffset.UtcNow).ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
            request.Headers.Add("X-Gitlab-Event", item.Name);
            request.Headers.Add("webhook-id", "delivery-1");
            request.Headers.Add("webhook-timestamp", time);
            request.Headers.Add("webhook-signature", SignedMessage.Sign(StandardKey, "delivery-1", time, Encoding.UTF8.GetBytes(item.Body)));
        }
        else
        {
            request.Headers.Add("X-GitHub-Event", item.Name);
            request.Headers.Add("X-GitHub-Delivery", Guid.NewGuid().ToString());
            if (item.Signature is { } signature)
            {
                request.Headers.Add("X-Hub-Signature-256", signature == "yes" ? Sign(Key, item.Body) : signature);
            }
        }

        using var response = await _client.SendAsync(request, Ct);
        return (response.StatusCode, response.StatusCode is HttpStatusCode.Accepted or HttpStatusCode.OK or HttpStatusCode.BadRequest
            ? await response.Content.ReadFromJsonAsync<WebhookResult>(AuditMeshJson.Options, Ct) : null);
    }

    /// <summary>The rest was known before and is still there.</summary>
    private static IEnumerable<JsonElement> Changed(JsonElement report) => report.GetProperty("findings").EnumerateArray().Where(static item => item.GetProperty("change").GetString() != "known");

    private Task ApplyAsync(Func<WebhookSettings, WebhookSettings> change) => _host.ApplyAsync(
        settings => settings with
        {
            Webhooks =
            [
                change(new WebhookSettings { Id = "api-github", Kind = WebhookKind.GitHub, Enabled = true, SecretRef = SecretRef.Parse("secret:github"), Project = "acme/orders-api", Repository = RepositoryId.Parse("orders-api") }),
                change(new WebhookSettings { Id = "api-gitlab", Kind = WebhookKind.GitLab, Enabled = true, SecretRef = SecretRef.Parse("secret:gitlab"), Project = "acme/orders-api", Repository = RepositoryId.Parse("orders-api") }),
            ],
        },
        Ct);

    private async Task<AuditRun> FindAsync(Guid? id) => Assert.Single(await QueryAsync(database => database.Runs.Where(row => row.Id == id)));

    private async Task<JsonElement> ReportAsync(Guid run)
    {
        using var viewer = _host.Client("viewer");
        return await viewer.GetFromJsonAsync<JsonElement>($"{AuditHost.Runs}/{run}/report?format=json", Ct);
    }

    private async Task<List<T>> QueryAsync<T>(Func<AuditMeshDbContext, IQueryable<T>> query)
    {
        await using var scope = _host.Services.CreateAsyncScope();
        return await query(scope.ServiceProvider.GetRequiredService<AuditMeshDbContext>()).ToListAsync(Ct);
    }
}
