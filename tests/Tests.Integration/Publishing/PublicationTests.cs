using System.Collections.Concurrent;
using Levante.AuditMesh.Application.Access;
using Levante.AuditMesh.Application.Commands;
using Levante.AuditMesh.Application.Publishing;
using Levante.AuditMesh.Application.Queries;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Access;
using Levante.AuditMesh.Domain.Findings;
using Levante.AuditMesh.Domain.Publishing;
using Levante.AuditMesh.Infrastructure.Publishing;
using Levante.AuditMesh.Persistence.Postgres;
using Levante.AuditMesh.Tests.Integration.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Levante.AuditMesh.Tests.Integration.Publishing;

/// <summary>A plan writes nothing outside, and an approved issue is written once whatever happens on the way.</summary>
public sealed class PublicationTests(PostgresFixture postgres) : IAsyncLifetime
{
    private readonly Tracker _tracker = new();
    private AuditPipeline _pipeline = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _pipeline = await AuditPipeline.CreateAsync(
            postgres, Ct, static settings => settings with { PublishTargets = [Target] },
            services => services.AddScoped<CommandExecutor>().AddScoped<Publications>().Replace(ServiceDescriptor.Singleton<IIssuePublisher>(_tracker)));
        await _pipeline.MoveAsync("orders-api", "guest-orders", Ct);
        await _pipeline.RunAsync(Ct);
    }

    public ValueTask DisposeAsync() => _pipeline.DisposeAsync();

    [Fact]
    public async Task Should_Call_Nobody_When_A_Publication_Is_Only_Planned()
    {
        var plan = await PrepareAsync();

        Assert.True(plan.Issues.Count >= 2);
        Assert.All(plan.Issues, static item => Assert.Equal(IssueAction.Create, item.Action));
        Assert.Equal((PublicationState.Planned, "fake:tracker"), (plan.State, plan.Destination));
        Assert.Null(await SendAsync());
        Assert.Empty(_tracker.Calls);
        Assert.Empty(await _pipeline.QueryAsync(static database => database.Deliveries, Ct));
    }

    [Fact]
    public async Task Should_Write_Every_Issue_Once_When_The_Publication_Is_Approved()
    {
        var plan = await PrepareAsync();
        await ApproveAsync(plan);
        await SendAllAsync();

        Assert.Equal(plan.Issues.Select(static item => item.Issue.Title).Order(), _tracker.Issues.Select(static item => item.Title).Order());
        Assert.All(await DeliveriesAsync(plan), static item => Assert.Equal((DeliveryStatus.Sent, true), (item.Status, item.Url is not null)));
        // Nothing has changed, so there is nothing to say again. A newer audit alone changes nothing either.
        await _pipeline.RunAsync(Ct);
        var empty = await PrepareAsync();
        Assert.Empty(empty.Issues);
        // It waits for nobody.
        Assert.Equal(PublicationState.Empty, empty.State);
        var skipped = Assert.Single((await PrepareAsync(plan.Issues[0].FindingId)).Skipped);
        Assert.Contains("Nothing has changed", skipped.Reason, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Should_Not_Write_A_Second_Issue_When_The_Answer_Is_Lost(bool timeout)
    {
        var plan = await PrepareAsync((await PrepareAsync()).Issues[0].FindingId);
        await ApproveAsync(plan);
        Exception failure = timeout ? new OperationCanceledException() : new PublishException(PublishFailure.Unavailable, "The tracker did not answer.");
        _tracker.AfterCreate = () => throw failure;

        var first = await SendAsync();
        Assert.Equal((DeliveryStatus.Pending, 1), (first!.Status, first.Attempts));
        Assert.Null(await SendAsync());
        _tracker.AfterCreate = null;
        await SendAllAsync();

        Assert.Single(_tracker.Issues);
        Assert.Equal(["find", "create", "find", "update"], _tracker.Calls);
        Assert.Equal((DeliveryStatus.Sent, 2), Assert.Single(await DeliveriesAsync(plan)) is var done ? (done.Status, done.Attempts) : default);
    }

    [Fact]
    public async Task Should_Keep_One_Issue_When_A_Worker_Disappears_And_The_Link_Is_Forgotten()
    {
        var plan = await PrepareAsync((await PrepareAsync()).Issues[0].FindingId);
        await ApproveAsync(plan);
        var lost = (await _pipeline.DoAsync<IPublicationStore, Delivery?>(static (store, ct) => store.ClaimAsync(TimeSpan.FromMinutes(3), ct), Ct))!;
        await _tracker.CreateAsync(Target, plan.Issues[0].Issue, Ct);
        Assert.Null(await SendAsync());

        await SendAllAsync();

        Assert.Single(_tracker.Issues);
        var late = lost with { Status = DeliveryStatus.Failed };
        Assert.False(await _pipeline.DoAsync<IPublicationStore, bool>((store, ct) => store.FinishAsync(late, null, ct), Ct));
        // A backup from before the publication does not know the issue.
        await _pipeline.DoAsync<AuditMeshDbContext, int>(static (database, ct) => database.ExternalIssues.ExecuteDeleteAsync(ct), Ct);
        await ApproveAsync(await PrepareAsync(plan.Issues[0].FindingId));
        await SendAllAsync();
        Assert.Single(_tracker.Issues);
    }

    [Fact]
    public async Task Should_Send_Nothing_Twice_When_Several_Workers_Send()
    {
        var plan = await PrepareAsync();
        await ApproveAsync(plan);

        while (true)
        {
            var results = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => SendAsync()));
            Assert.True(results.Count(static item => item is not null) <= 4);
            if (results.All(static item => item is null))
            {
                break;
            }
        }

        Assert.Equal(plan.Issues.Count, _tracker.Issues.Count);
        Assert.Equal(1, _tracker.MostAtOnce);
    }

    [Fact]
    public async Task Should_Not_Approve_A_New_Issue_When_Another_Plan_Has_Made_It()
    {
        var first = await PrepareAsync();
        var finding = first.Issues[0].FindingId;
        var second = await PrepareAsync(finding);
        await ApproveAsync(first);
        await SendAllAsync();

        var refused = await Assert.ThrowsAsync<InvalidCommandException>(() => ApproveAsync(second));

        Assert.Contains("got an issue after this plan", refused.Message, StringComparison.Ordinal);
        var store = await _pipeline.DoAsync<IPublicationStore, IReadOnlyList<Publication>>(
            (item, ct) => item.ListAsync(TestData.Shop, null, finding, PageRequest.Create(null, null), ct), Ct);
        Assert.Equal([second.Id, first.Id], store.Select(static item => item.Id));
        Assert.Empty(await _pipeline.DoAsync<IPublicationStore, IReadOnlyList<Publication>>(
            (item, ct) => item.ListAsync(TestData.Shop, null, Guid.NewGuid(), PageRequest.Create(null, null), ct), Ct));
    }

    [Fact]
    public async Task Should_Never_Send_A_Plan_When_A_Person_Refused_It()
    {
        var plan = await PrepareAsync();
        await Assert.ThrowsAsync<AccessForbiddenException>(() => RefuseAsync(Role.Viewer, "No."));
        await Assert.ThrowsAsync<InvalidCommandException>(() => RefuseAsync(Role.Reviewer, " "));

        var refused = await RefuseAsync(Role.Reviewer, "The team knows it.");

        Assert.Equal((PublicationState.Refused, "The team knows it."), (refused.State, refused.RefusalReason));
        Assert.NotNull(refused.RefusedBy);
        await Assert.ThrowsAsync<InvalidCommandException>(() => ApproveAsync(plan));
        await Assert.ThrowsAsync<InvalidCommandException>(() => RefuseAsync(Role.Reviewer, "Again."));
        Assert.Null(await SendAsync());
        Assert.Empty(_tracker.Calls);
        // The findings are free for another plan.
        Assert.Equal(plan.Issues.Count, (await PrepareAsync()).Issues.Count);

        Task<PublicationView> RefuseAsync(Role role, string reason) => _pipeline.DoAsync<Publications, PublicationView>(
            (service, ct) => service.RefuseAsync(Access(role), new RefusePublication(Guid.NewGuid().ToString(), TestData.Shop, plan.Id, reason), ct), Ct);
    }

    [Fact]
    public async Task Should_Refuse_When_The_Approval_Is_Not_For_This_Content_Target_Or_Person()
    {
        var plan = await PrepareAsync();
        await Assert.ThrowsAsync<AccessForbiddenException>(() => ApproveAsync(plan, Role.Operator));
        await Assert.ThrowsAsync<ObjectNotFoundException>(() => ApproveAsync(plan, Role.Admin, "orders-api"));
        await RefusedAsync(plan with { ContentHash = new string('0', 64) }, "another content");

        await ChangeTargetAsync(static target => target with { Enabled = false });
        await RefusedAsync(plan, "switched off");
        await ChangeTargetAsync(static target => target with { Repositories = [RepositoryId.Parse("orders-api")] });
        await RefusedAsync(plan, "has changed");
        await ChangeTargetAsync(static target => target);
        await ApproveAsync(plan);
        await RefusedAsync(plan, "Only a new plan");
        await RefusedAsync(await PrepareAsync(), "has not ended");

        await SendAllAsync();
        await ChangeTargetAsync(static target => target with { Labels = ["other"] });
        var late = await PrepareAsync();
        _pipeline.Time.Advance(TimeSpan.FromHours(25));
        await RefusedAsync(late, "Only a new plan");

        async Task RefusedAsync(PublicationView publication, string reason) =>
            Assert.Contains(reason, (await Assert.ThrowsAsync<InvalidCommandException>(() => ApproveAsync(publication))).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Should_Not_Send_When_Something_Changed_After_The_Approval()
    {
        var plan = await PrepareAsync();
        await ApproveAsync(plan);
        await _pipeline.DoAsync<AuditMeshDbContext, int>(
            (database, ct) => database.Findings.Where(row => row.Id == plan.Issues[0].FindingId).ExecuteUpdateAsync(static set => set.SetProperty(static row => row.Version, 2), ct), Ct);
        Assert.Equal(DeliveryStatus.Superseded, (await SendAsync())!.Status);

        await ChangeTargetAsync(static target => target with { Enabled = false });
        var blocked = (await SendAsync())!;
        Assert.Equal(DeliveryStatus.Blocked, blocked.Status);
        Assert.Empty(_tracker.Issues);

        await ChangeTargetAsync(static target => target);
        await RetryAsync(blocked);
        Assert.Equal((blocked.FindingId, DeliveryStatus.Sent), await SendAsync() is { } sent ? (sent.FindingId, sent.Status) : default);
    }

    [Theory]
    [InlineData(PublishFailure.Refused, DeliveryStatus.Blocked, 1, 1)]
    [InlineData(PublishFailure.Invalid, DeliveryStatus.Failed, 1, 1)]
    [InlineData(PublishFailure.Unavailable, DeliveryStatus.Failed, 6, 6)]
    public async Task Should_Stop_And_Show_The_Reason_When_The_Tracker_Refuses(PublishFailure failure, DeliveryStatus expected, int attempts, int calls)
    {
        var plan = await PrepareAsync((await PrepareAsync()).Issues[0].FindingId);
        await ApproveAsync(plan);
        _tracker.BeforeFind = () => throw new PublishException(failure, "The reason.");

        await SendAllAsync();

        var delivery = Assert.Single(await DeliveriesAsync(plan));
        Assert.Equal((expected, attempts, "The reason."), (delivery.Status, delivery.Attempts, delivery.Reason));
        Assert.Equal(calls, _tracker.Calls.Count);
    }

    [Fact]
    public async Task Should_Wait_Without_Using_An_Attempt_When_The_Tracker_Limits_The_Rate()
    {
        var plan = await PrepareAsync((await PrepareAsync()).Issues[0].FindingId);
        await ApproveAsync(plan);
        _tracker.BeforeFind = () => throw new PublishException(PublishFailure.Limited, "Too many requests.", TimeSpan.FromMinutes(10));

        var waiting = (await SendAsync())!;
        Assert.Equal((DeliveryStatus.Pending, 0, _pipeline.Time.GetUtcNow().AddMinutes(10)), (waiting.Status, waiting.Attempts, waiting.AvailableAt));
        _pipeline.Time.Advance(TimeSpan.FromMinutes(9));
        Assert.Null(await SendAsync());

        _tracker.BeforeFind = null;
        await SendAllAsync();
        Assert.Single(_tracker.Issues);
    }

    [Fact]
    public async Task Should_Close_The_Issue_When_The_Finding_Is_Resolved()
    {
        await ApproveAsync(await PrepareAsync());
        await SendAllAsync();
        await _pipeline.MoveAsync("orders-api", "stock-lock", Ct);
        await _pipeline.RunAsync(Ct);

        var plan = await PrepareAsync();
        var closing = Assert.Single(plan.Issues, static item => item.Action == IssueAction.Close);
        await ApproveAsync(plan);
        await SendAllAsync();

        Assert.True(Assert.Single(_tracker.Issues, item => item.Body.Contains(IssueText.Marker(closing.FindingId), StringComparison.Ordinal)).Closed);
        var link = Assert.Single(await _pipeline.DoAsync<Publications, IReadOnlyList<IssueLinkView>>((service, ct) => service.ListIssuesAsync(Access(), TestData.Shop, closing.FindingId, ct), Ct));
        Assert.True(link.Closed);
    }

    private static readonly PublishTargetSettings Target = new()
    {
        Id = "tracker",
        Kind = PublishKind.Fake,
        Enabled = true,
        Repositories = [RepositoryId.Parse("orders-api"), RepositoryId.Parse("orders-web"), RepositoryId.Parse("orders-worker")],
        MinSeverity = Severity.Info,
        Labels = ["audit"],
    };

    private static AccessContext Access(Role role = Role.Admin, string? repository = null) => new()
    {
        Actor = "tester",
        Role = role,
        Channel = AccessChannel.Rest,
        Grants = [new WorkspaceGrant { Workspace = TestData.Shop, Repositories = repository is null ? null : new HashSet<RepositoryId> { RepositoryId.Parse(repository) } }],
    };

    private Task<PublicationView> PrepareAsync(params Guid[] findings) => _pipeline.DoAsync<Publications, PublicationView>(
        (service, ct) => service.PrepareAsync(Access(Role.Reviewer), new PreparePublication(Guid.NewGuid().ToString(), TestData.Shop, "tracker", findings), ct), Ct);

    private Task<PublicationView> ApproveAsync(PublicationView plan, Role role = Role.Admin, string? repository = null) => _pipeline.DoAsync<Publications, PublicationView>(
        (service, ct) => service.ApproveAsync(Access(role, repository), new ApprovePublication(Guid.NewGuid().ToString(), TestData.Shop, plan.Id, plan.ContentHash), ct), Ct);

    private Task RetryAsync(Delivery delivery) => _pipeline.DoAsync<Publications, DeliveryView>(
        (service, ct) => service.RetryAsync(Access(), new RetryDelivery(Guid.NewGuid().ToString(), TestData.Shop, delivery.PublicationId, delivery.Id), ct), Ct);

    private async Task<IReadOnlyList<DeliveryView>> DeliveriesAsync(PublicationView plan) =>
        (await _pipeline.DoAsync<Publications, PublicationDetails>((service, ct) => service.GetAsync(Access(), TestData.Shop, plan.Id, ct), Ct)).Deliveries;

    private Task<Delivery?> SendAsync() => _pipeline.DoAsync<PublicationSender, Delivery?>(static (sender, ct) => sender.SendNextAsync(ct), Ct);

    /// <summary>Goes on until every pause is over.</summary>
    private async Task SendAllAsync()
    {
        for (var idle = 0; idle < 3;)
        {
            if (await SendAsync() is null)
            {
                idle++;
                _pipeline.Time.Advance(TimeSpan.FromHours(1));
            }
            else
            {
                idle = 0;
            }
        }
    }

    private Task ChangeTargetAsync(Func<PublishTargetSettings, PublishTargetSettings> change) => _pipeline.DoAsync<ISettingsStore, bool>(
        async (store, ct) => await store.ApplyAsync((await store.FindAsync(TestData.Shop, ct))! with { PublishTargets = [change(Target)] }, ct), Ct);

    /// <summary>A tracker that keeps issues and fails when it is told to.</summary>
    private sealed class Tracker : IIssuePublisher
    {
        private readonly FakePublisher _inner = new();
        private int _running;

        public PublishKind Kind => PublishKind.Fake;

        public Action? BeforeFind { get; set; }

        /// <summary>The issue exists already when this is called.</summary>
        public Action? AfterCreate { get; set; }

        public ConcurrentQueue<string> Calls { get; } = [];

        public int MostAtOnce { get; private set; }

        public List<IssueContent> Issues => [.. _inner.Issues.Values];

        public string Describe(PublishTargetSettings target) => _inner.Describe(target);

        public Task<PublishedIssue?> FindAsync(PublishTargetSettings target, Guid findingId, CancellationToken ct) => CallAsync("find", async () =>
        {
            BeforeFind?.Invoke();
            return await _inner.FindAsync(target, findingId, ct);
        });

        public Task<PublishedIssue?> GetAsync(PublishTargetSettings target, string id, CancellationToken ct) => _inner.GetAsync(target, id, ct);

        public Task<PublishedIssue> CreateAsync(PublishTargetSettings target, IssueContent content, CancellationToken ct) => CallAsync("create", async () =>
        {
            var issue = await _inner.CreateAsync(target, content, ct);
            await Task.Delay(20, ct);
            AfterCreate?.Invoke();
            return issue;
        });

        public Task<PublishedIssue> UpdateAsync(PublishTargetSettings target, string id, IssueContent content, CancellationToken ct) =>
            CallAsync("update", () => _inner.UpdateAsync(target, id, content, ct));

        private async Task<T> CallAsync<T>(string name, Func<Task<T>> call)
        {
            Calls.Enqueue(name);
            MostAtOnce = Math.Max(MostAtOnce, Interlocked.Increment(ref _running));
            try
            {
                return await call();
            }
            finally
            {
                Interlocked.Decrement(ref _running);
            }
        }
    }
}
