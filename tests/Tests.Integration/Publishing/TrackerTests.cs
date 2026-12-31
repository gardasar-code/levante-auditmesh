using System.Globalization;
using Levante.AuditMesh.Application.Access;
using Levante.AuditMesh.Application.Commands;
using Levante.AuditMesh.Application.Notifications;
using Levante.AuditMesh.Application.Publishing;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Access;
using Levante.AuditMesh.Domain.Findings;
using Levante.AuditMesh.Domain.Publishing;
using Levante.AuditMesh.Infrastructure;
using Levante.AuditMesh.Infrastructure.Integrations;
using Levante.AuditMesh.Persistence.Postgres;
using Levante.AuditMesh.Tests.Integration.Persistence;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Levante.AuditMesh.Tests.Integration.Publishing;

/// <summary>The same rules hold for both trackers. The servers are stand-ins in this process; no real tracker is called.</summary>
public sealed class TrackerTests(PostgresFixture postgres) : IAsyncLifetime
{
    private readonly TemporaryDirectory _secrets = new();
    private TrackerServer _server = null!;
    private AuditPipeline _pipeline = null!;

    public static TheoryData<PublishKind> Kinds => [PublishKind.GitHub, PublishKind.GitLab];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public async ValueTask DisposeAsync()
    {
        await _pipeline.DisposeAsync();
        await _server.DisposeAsync();
        _secrets.Dispose();
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task Should_Write_The_Approved_Text_And_Nothing_Else_When_It_Is_Sent(PublishKind kind)
    {
        await StartAsync(kind);
        var plan = await ApproveAsync();
        Assert.Empty(_server.Requests);

        await SendAllAsync();

        var planned = plan.Issues.Select(static item => (item.Issue.Title, item.Issue.Body)).Order();
        Assert.Equal(planned, _server.Issues.Select(static item => (item.Title, item.Text)).Order());
        Assert.All(_server.Issues, static item => Assert.Equal(["audit", "from: tool"], item.Labels));
        Assert.Equal($"{kind.ToString().ToLowerInvariant()}:{new Uri(_server.Address).Authority}/{_server.Project}", plan.Destination);
        var link = Assert.Single(await LinksAsync(plan.Issues[0].FindingId));
        Assert.StartsWith("https://tracker.example/", link.Url, StringComparison.Ordinal);
        Assert.Equal((false, false), (link.Closed, link.Missing));
        Assert.All(_server.Requests, static item => Assert.DoesNotContain(TrackerServer.Token, item.Path + item.Body, StringComparison.Ordinal));
        Assert.Empty((await PrepareAsync()).Issues);
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task Should_Have_One_Issue_When_The_Answer_Is_Lost(PublishKind kind)
    {
        await StartAsync(kind);
        var finding = (await PrepareAsync()).Issues[0].FindingId;
        await ApproveAsync(finding);
        _server.After = static request => request.Method == "POST" ? Results.StatusCode(502) : null;
        var first = (await SendAsync())!;
        Assert.Equal((DeliveryStatus.Pending, "The server failed with 502."), (first.Status, first.Reason));
        Assert.Single(_server.Issues);
        for (var other = 0; other < 150; other++)
        {
            _server.Add(author: 7, "Something else.");
        }

        _server.After = null;
        await SendAllAsync();

        Assert.Single(_server.Issues, item => item.Text.Contains(IssueText.Marker(finding), StringComparison.Ordinal));
        Assert.Equal("1", Assert.Single(await LinksAsync(finding)).ExternalId);
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task Should_Not_Touch_It_When_A_Stranger_Wrote_The_Mark(PublishKind kind)
    {
        await StartAsync(kind);
        var finding = (await PrepareAsync()).Issues[0].FindingId;
        var planted = _server.Add(author: 99, IssueText.Marker(finding));
        var change = kind == PublishKind.GitHub ? _server.Add(author: 7, IssueText.Marker(finding), pullRequest: true) : null;

        await ApproveAsync(finding);
        await SendAllAsync();

        Assert.Equal(IssueText.Marker(finding), planted.Text);
        Assert.True(change is null || change.Text == IssueText.Marker(finding));
        Assert.Equal(_server.Issues[^1].Number.ToString(CultureInfo.InvariantCulture), Assert.Single(await LinksAsync(finding)).ExternalId);
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task Should_Keep_The_Work_Of_People_When_An_Issue_Is_Updated(PublishKind kind)
    {
        await StartAsync(kind);
        await ApproveAsync();
        await SendAllAsync();
        foreach (var issue in _server.Issues)
        {
            issue.Labels.Add("team-a");
        }

        await _pipeline.MoveAsync("orders-api", "stock-lock", Ct);
        await _pipeline.RunAsync(Ct);
        var plan = await ApproveAsync();
        Assert.Contains(plan.Issues, static item => item.Action == IssueAction.Close);
        await SendAllAsync();

        Assert.All(plan.Issues, item => Assert.Equal(item.Issue.Closed, IssueOf(item.FindingId)?.Closed));
        Assert.All(_server.Issues.Where(item => plan.Issues.Any(planned => IssueOf(planned.FindingId) == item)), static item => Assert.Superset(new HashSet<string> { "team-a", "audit" }, item.Labels.ToHashSet()));
    }

    [Theory]
    [InlineData(PublishKind.GitHub, 401, "The server does not accept the credential (401).")]
    [InlineData(PublishKind.GitLab, 403, "The credential has no right to do this (403).")]
    [InlineData(PublishKind.GitHub, 404, "The project does not exist, or the credential cannot see it.")]
    [InlineData(PublishKind.GitLab, 301, "The server answered with a redirect.")]
    public async Task Should_Name_The_Reason_When_A_Right_Is_Missing(PublishKind kind, int status, string reason)
    {
        await StartAsync(kind);
        await ApproveAsync((await PrepareAsync()).Issues[0].FindingId);
        _server.Before = request => request.Path.Value!.EndsWith("orders", StringComparison.Ordinal) ? Results.Text("canary-answer", statusCode: status) : null;

        var delivery = (await SendAsync())!;

        Assert.Equal((DeliveryStatus.Blocked, reason), (delivery.Status, delivery.Reason));
        Assert.Empty(_server.Issues);
        // After a person has corrected it, the same approval is enough.
        _server.Before = null;
        await RetryAsync(delivery);
        Assert.Equal(DeliveryStatus.Sent, (await SendAsync())!.Status);
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task Should_Write_Nothing_When_Everybody_Could_Read_It(PublishKind kind)
    {
        await StartAsync(kind);
        await ApproveAsync((await PrepareAsync()).Issues[0].FindingId);
        _server.IsPublic = true;
        var refused = (await SendAsync())!;
        Assert.Equal(DeliveryStatus.Blocked, refused.Status);
        Assert.Contains("allowPublic", refused.Reason, StringComparison.Ordinal);

        await ChangeTargetAsync(target => target with { AllowPublic = true });
        _server.HasIssues = false;
        await RetryAsync(refused);
        Assert.Equal("Issues are switched off in the project.", (await SendAsync())!.Reason);
        Assert.Empty(_server.Issues);

        _server.HasIssues = true;
        await RetryAsync(refused);
        Assert.Equal(DeliveryStatus.Sent, (await SendAsync())!.Status);
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task Should_Say_So_When_The_Tracker_Drops_The_Labels(PublishKind kind)
    {
        await StartAsync(kind);
        _server.CanSetLabels = false;
        await ApproveAsync((await PrepareAsync()).Issues[0].FindingId);

        var delivery = (await SendAsync())!;

        Assert.Equal(DeliveryStatus.Sent, delivery.Status);
        Assert.Contains("did not take the labels", delivery.Reason, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(403, "retry-after", "120")]
    [InlineData(429, "retry-after", "120")]
    [InlineData(403, "x-ratelimit-reset", null)]
    public async Task Should_Wait_As_Long_As_The_Server_Asks_When_The_Rate_Is_Limited(int status, string header, string? value)
    {
        await StartAsync(PublishKind.GitHub);
        await ApproveAsync((await PrepareAsync()).Issues[0].FindingId);
        _server.Before = request =>
        {
            request.HttpContext.Response.Headers["x-ratelimit-remaining"] = "0";
            request.HttpContext.Response.Headers[header] = value ?? DateTimeOffset.UtcNow.AddMinutes(2).ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
            return Results.StatusCode(status);
        };

        var delivery = (await SendAsync())!;

        Assert.Equal((DeliveryStatus.Pending, 0, "The server asks to wait."), (delivery.Status, delivery.Attempts, delivery.Reason));
        Assert.InRange(delivery.AvailableAt - _pipeline.Time.GetUtcNow(), TimeSpan.FromSeconds(100), TimeSpan.FromSeconds(121));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task Should_Show_What_Became_Of_The_Issues_When_People_Work_In_The_Tracker(PublishKind kind)
    {
        await StartAsync(kind);
        var ids = (await PrepareAsync()).Issues.Take(2).Select(static item => item.FindingId).ToArray();
        await ApproveAsync(ids);
        await SendAllAsync();
        await WatchAsync();
        var findings = await _pipeline.QueryAsync(static database => database.Findings, Ct);

        IssueOf(ids[0])!.Closed = true;
        _server.Issues.Remove(IssueOf(ids[1])!);
        // Looked at a moment ago.
        Assert.Null(await CheckAsync());
        _pipeline.Time.Advance(TimeSpan.FromHours(7));
        await WatchAsync();

        Assert.True(Assert.Single(await LinksAsync(ids[0])).Closed);
        Assert.True(Assert.Single(await LinksAsync(ids[1])).Missing);
        Assert.Equal(findings.Select(static item => (item.Id, item.Status, item.Version)).Order(), (await _pipeline.QueryAsync(static database => database.Findings, Ct)).Select(static item => (item.Id, item.Status, item.Version)).Order());
        // The closed one is left to its people until the finding changes, the removed one can be written again.
        var plan = await ApproveAsync(ids);
        Assert.Equal((ids[1], IssueAction.Create), Assert.Single(plan.Issues) is var item ? (item.FindingId, item.Action) : default);
        await SendAllAsync();
        Assert.False(Assert.Single(await LinksAsync(ids[1])).Missing);
        await ChangeTargetAsync(static target => target with { Labels = ["other"] });
        Assert.Contains((await PrepareAsync()).Issues, planned => planned.FindingId == ids[0] && planned.Action == IssueAction.Reopen);
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task Should_Not_Call_An_Issue_Removed_When_Only_The_Right_Is_Gone(PublishKind kind)
    {
        await StartAsync(kind);
        var finding = (await PrepareAsync()).Issues[0].FindingId;
        await ApproveAsync(finding);
        await SendAllAsync();
        _pipeline.Time.Advance(TimeSpan.FromHours(7));
        _server.Before = static request => request.Path.Value!.Contains("/issues", StringComparison.Ordinal) ? Results.NotFound() : null;

        Assert.NotNull((await CheckAsync())!.Value.Problem);
        Assert.Null(await CheckAsync());
        Assert.False(Assert.Single(await LinksAsync(finding)).Missing);

        _server.Before = null;
        _server.Issues.Clear();
        await ChangeTargetAsync(static target => target with { Labels = ["other"] });
        await ApproveAsync(finding);
        var delivery = (await SendAsync())!;
        Assert.Equal(DeliveryStatus.Blocked, delivery.Status);
        Assert.True(Assert.Single(await LinksAsync(finding)).Missing);
    }

    [Theory]
    [InlineData("<html>canary-answer</html>")]
    [InlineData("[]")]
    [InlineData("""{"id":1,"login":null}""")]
    public async Task Should_Stop_When_The_Answer_Is_Not_The_One_Of_A_Tracker(string answer)
    {
        await StartAsync(PublishKind.GitHub);
        await ApproveAsync((await PrepareAsync()).Issues[0].FindingId);
        _server.Before = _ => Results.Text(answer, "application/json");

        var delivery = (await SendAsync())!;

        Assert.Equal((DeliveryStatus.Blocked, "The answer is not the one of this kind of tracker. Check the address."), (delivery.Status, delivery.Reason));
    }

    private async Task StartAsync(PublishKind kind)
    {
        await File.WriteAllTextAsync(_secrets.Combine("tracker"), TrackerServer.Token + "\n", Ct);
        _server = new TrackerServer(kind);
        await _server.StartAsync(Ct);
        _pipeline = await AuditPipeline.CreateAsync(
            postgres, Ct, settings => settings with { PublishTargets = [Target(kind)] },
            services => services.AddScoped<CommandExecutor>().AddScoped<Publications>().AddIntegrations(
                new IntegrationOptions { PrivateHosts = [new Uri(_server.Address).Authority], SecretsDirectory = _secrets.Path }, new PortalAddress(null)));
        await _pipeline.MoveAsync("orders-api", "guest-orders", Ct);
        await _pipeline.RunAsync(Ct);
    }

    private PublishTargetSettings Target(PublishKind kind) => new()
    {
        Id = "tracker",
        Kind = kind,
        Enabled = true,
        ApiUrl = $"{_server.Address}/api",
        Project = _server.Project,
        CredentialsRef = SecretRef.Parse("secret:tracker"),
        Repositories = [RepositoryId.Parse("orders-api"), RepositoryId.Parse("orders-web"), RepositoryId.Parse("orders-worker")],
        MinSeverity = Severity.Info,
        Labels = ["audit", "from: tool"],
    };

    private TrackerServer.Issue? IssueOf(Guid finding) => _server.Issues.LastOrDefault(item => item.Author == 7 && item.Text.Contains(IssueText.Marker(finding), StringComparison.Ordinal));

    private static AccessContext Access() => new() { Actor = "tester", Role = Role.Admin, Channel = AccessChannel.Rest, Grants = [new WorkspaceGrant { Workspace = TestData.Shop }] };

    private Task<PublicationView> PrepareAsync(params Guid[] findings) => _pipeline.DoAsync<Publications, PublicationView>(
        (service, ct) => service.PrepareAsync(Access(), new PreparePublication(Guid.NewGuid().ToString(), TestData.Shop, "tracker", findings), ct), Ct);

    private async Task<PublicationView> ApproveAsync(params Guid[] findings)
    {
        var plan = await PrepareAsync(findings);
        return await _pipeline.DoAsync<Publications, PublicationView>(
            (service, ct) => service.ApproveAsync(Access(), new ApprovePublication(Guid.NewGuid().ToString(), TestData.Shop, plan.Id, plan.ContentHash), ct), Ct);
    }

    private Task RetryAsync(Delivery delivery) => _pipeline.DoAsync<Publications, DeliveryView>(
        (service, ct) => service.RetryAsync(Access(), new RetryDelivery(Guid.NewGuid().ToString(), TestData.Shop, delivery.PublicationId, delivery.Id), ct), Ct);

    private Task<IReadOnlyList<IssueLinkView>> LinksAsync(Guid finding) =>
        _pipeline.DoAsync<Publications, IReadOnlyList<IssueLinkView>>((service, ct) => service.ListIssuesAsync(Access(), TestData.Shop, finding, ct), Ct);

    private Task<Delivery?> SendAsync() => _pipeline.DoAsync<PublicationSender, Delivery?>(static (sender, ct) => sender.SendNextAsync(ct), Ct);

    private Task<(string Destination, string? Problem)?> CheckAsync() =>
        _pipeline.DoAsync<IssueWatcher, (string, string?)?>(static (watcher, ct) => watcher.CheckNextAsync(ct), Ct);

    private async Task WatchAsync()
    {
        while (await CheckAsync() is { } check)
        {
            Assert.Null(check.Problem);
        }
    }

    private async Task SendAllAsync()
    {
        for (var idle = 0; idle < 3;)
        {
            if (await SendAsync() is null)
            {
                idle++;
                _pipeline.Time.Advance(TimeSpan.FromMinutes(20));
            }
            else
            {
                idle = 0;
            }
        }
    }

    private Task ChangeTargetAsync(Func<PublishTargetSettings, PublishTargetSettings> change) => _pipeline.DoAsync<ISettingsStore, bool>(
        async (store, ct) =>
        {
            var current = (await store.FindAsync(TestData.Shop, ct))!;
            return await store.ApplyAsync(current with { PublishTargets = [change(current.PublishTargets[0])] }, ct);
        },
        Ct);
}
