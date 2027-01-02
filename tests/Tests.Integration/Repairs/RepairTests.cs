using Levante.AuditMesh.Application.Access;
using Levante.AuditMesh.Application.Commands;
using Levante.AuditMesh.Application.Notifications;
using Levante.AuditMesh.Application.Repairs;
using Levante.AuditMesh.Application.Reproduction;
using Levante.AuditMesh.Application.Runs;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Access;
using Levante.AuditMesh.Domain.Findings;
using Levante.AuditMesh.Domain.Repairs;
using Levante.AuditMesh.Domain.Runs;
using Levante.AuditMesh.Infrastructure;
using Levante.AuditMesh.Infrastructure.Integrations;
using Levante.AuditMesh.Persistence.Postgres;
using Levante.AuditMesh.Tests.Fixtures;
using Levante.AuditMesh.Tests.Integration.Agents;
using Levante.AuditMesh.Tests.Integration.Persistence;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Levante.AuditMesh.Tests.Integration.Repairs;

/// <summary>
/// The way of a repair from the request to its withdrawal. The sandbox reads the code instead of running it, and the git servers are
/// stand-ins in this process; no real server is called.
/// </summary>
public sealed class RepairTests(PostgresFixture postgres) : IAsyncLifetime
{
    private const string File = "src/search/orderSearch.ts";

    private readonly TemporaryDirectory _secrets = new();
    private readonly ReadingSandbox _sandbox = new();
    private GitServer _server = new(PublishKind.GitHub);
    private AuditPipeline _pipeline = null!;
    private Finding _finding = null!;
    private CommitSha _commit;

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
    public async Task Should_Write_One_Branch_And_One_Draft_When_A_Tested_Patch_Is_Approved(PublishKind kind)
    {
        await StartAsync(kind);

        var patch = await ProposeAsync();

        Assert.Equal((PatchStatus.Proposed, PatchCheck.Repaired, true), (patch.Status, patch.Check, patch.CanBeApproved));
        var details = await AskAsync((patches, ct) => patches.GetAsync(Viewer, TestData.Shop, patch.Id, ct));
        Assert.Contains("+    const current = ++this.last;", details.Diff, StringComparison.Ordinal);
        // Nobody has heard of it yet.
        Assert.Null(await SendAsync());
        Assert.Empty(_server.Writes);

        await ApproveAsync(patch);
        var sent = (await SendAsync())!;

        Assert.Equal((PatchStatus.Published, null), (sent.Status, sent.Reason));
        var request = Assert.Single(_server.Requests);
        Assert.Equal((patch.Branch, SyntheticRepository.Branch, true), (request.Branch, request.Base, request.IsDraft));
        Assert.Contains(_commit.Value, request.Text, StringComparison.Ordinal);
        Assert.StartsWith("https://git.example/", sent.Url, StringComparison.Ordinal);
        var commit = _server.Commits[_server.Branches[patch.Branch]];
        Assert.Equal([_commit.Value], commit.Parents);
        Assert.Contains("if (current === this.last)", _server.Read(patch.Branch, File), StringComparison.Ordinal);
        // The branch of the people is as it was, and nothing asked for a merge.
        Assert.Equal(_commit.Value, _server.Branches[SyntheticRepository.Branch]);
        Assert.DoesNotContain(_server.Writes, static item => item.Contains("merge", StringComparison.Ordinal) && !item.EndsWith("/merge_requests", StringComparison.Ordinal));
        Assert.Null(await SendAsync());
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task Should_Write_Nothing_When_The_Branch_Has_Moved_After_The_Approval(PublishKind kind)
    {
        await StartAsync(kind);
        await ApproveAsync(await ProposeAsync());
        _server.Push(SyntheticRepository.Branch, "README.md", "newer");

        var sent = (await SendAsync())!;

        Assert.Equal(PatchStatus.Outdated, sent.Status);
        Assert.Empty(_server.Writes);
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task Should_Take_The_Branch_Back_When_The_Base_Moves_Between_The_Calls(PublishKind kind)
    {
        await StartAsync(kind);
        await ApproveAsync(await ProposeAsync());
        _server.After = request =>
        {
            if (request.Method == "POST" && _server.Branches.Count == 2)
            {
                _server.After = null;
                _server.Push(SyntheticRepository.Branch, "README.md", "newer");
            }

            return null;
        };

        Assert.Equal(PatchStatus.Outdated, (await SendAsync())!.Status);

        Assert.Single(_server.Branches);
        Assert.Empty(_server.Requests);
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task Should_Write_Nothing_Twice_When_Answers_Are_Lost(PublishKind kind)
    {
        await StartAsync(kind);
        var patch = await ProposeAsync();
        await ApproveAsync(patch);
        // First the answer about the branch, then the one about the request.
        _server.After = _ => _server.Branches.Count == 2 ? Results.StatusCode(502) : null;
        Assert.Equal((PatchStatus.Approved, "The server failed with 502."), await SendAsync() is { } first ? (first.Status, first.Reason) : default);
        _server.After = _ => _server.Requests.Count == 1 ? Results.StatusCode(502) : null;
        _pipeline.Time.Advance(TimeSpan.FromHours(1));
        Assert.Equal(PatchStatus.Approved, (await SendAsync())!.Status);
        _server.After = null;
        // The request exists, so a base that moves now changes nothing about it.
        _server.Push(SyntheticRepository.Branch, "README.md", "newer");
        _pipeline.Time.Advance(TimeSpan.FromHours(1));

        Assert.Equal(PatchStatus.Published, (await SendAsync())!.Status);

        Assert.Single(_server.Requests);
        Assert.Equal(2, _server.Branches.Count);
        Assert.Single(_server.Commits.Values, static item => item.Message.StartsWith("Repair reliability.stale-response", StringComparison.Ordinal));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task Should_Stop_When_The_Branch_Of_The_Patch_Has_Another_Content(PublishKind kind)
    {
        await StartAsync(kind);
        var patch = await ProposeAsync();
        await ApproveAsync(patch);
        _server.Branches[patch.Branch] = _commit.Value;
        _server.Push(patch.Branch, File, "something else");

        Assert.Equal(PatchStatus.Blocked, (await SendAsync())!.Status);

        Assert.Empty(_server.Writes);
        // It is not ours, so a withdrawal leaves it alone too.
        await WithdrawAsync(patch);
        Assert.Equal(PatchStatus.Withdrawn, (await SendAsync())!.Status);
        Assert.Equal("something else", _server.Read(patch.Branch, File));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task Should_Close_The_Request_And_Remove_The_Branch_When_The_Patch_Is_Withdrawn(PublishKind kind)
    {
        await StartAsync(kind);
        var patch = await PublishAsync();

        await WithdrawAsync(patch);
        Assert.Equal((PatchStatus.Withdrawn, null), await SendAsync() is { } sent ? (sent.Status, sent.Reason) : default);

        Assert.Equal("closed", Assert.Single(_server.Requests).State);
        Assert.Equal([SyntheticRepository.Branch], _server.Branches.Keys);
        Assert.Equal("The owner repairs it.", Assert.Single((await ListAsync()).Items).WithdrawalReason);
        // The way is free for another one.
        Assert.Null((await ListAsync()).Problem);
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task Should_Keep_The_Work_Of_People_When_The_Patch_Is_Withdrawn(PublishKind kind)
    {
        await StartAsync(kind);
        var patch = await PublishAsync();
        _server.Push(patch.Branch, "README.md", "by a person");
        await WithdrawAsync(patch);

        var sent = (await SendAsync())!;

        Assert.Equal(PatchStatus.Withdrawn, sent.Status);
        Assert.Contains("the branch has other commits", sent.Reason, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("by a person", _server.Read(patch.Branch, "README.md"));
    }

    /// <summary>The server wants a pause after the branch, or after the request. Or the token may not open requests.</summary>
    [Theory]
    [InlineData(PublishKind.GitHub, false, 429, PatchStatus.Approved)]
    [InlineData(PublishKind.GitHub, true, 429, PatchStatus.Approved)]
    [InlineData(PublishKind.GitHub, false, 403, PatchStatus.Blocked)]
    [InlineData(PublishKind.GitLab, false, 429, PatchStatus.Approved)]
    [InlineData(PublishKind.GitLab, true, 429, PatchStatus.Approved)]
    [InlineData(PublishKind.GitLab, false, 403, PatchStatus.Blocked)]
    public async Task Should_Take_Back_What_An_Attempt_Left_When_The_Patch_Is_Withdrawn_Before_It_Was_Published(PublishKind kind, bool requested, int answer, PatchStatus expected)
    {
        await StartAsync(kind);
        var patch = await ProposeAsync();
        await ApproveAsync(patch);
        _server.After = _ => (requested ? _server.Requests.Count == 1 : _server.Branches.Count == 2) ? Results.StatusCode(answer) : null;
        Assert.Equal(expected, (await SendAsync())!.Status);
        _server.After = null;
        Assert.Equal(2, _server.Branches.Count);

        await WithdrawAsync(patch);
        Assert.Equal((PatchStatus.Withdrawn, null), await SendAsync() is { } sent ? (sent.Status, sent.Reason) : default);

        Assert.Equal([SyntheticRepository.Branch], _server.Branches.Keys);
        Assert.Equal(requested ? ["closed"] : [], _server.Requests.Select(static item => item.State));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task Should_Ask_For_A_Withdrawal_When_The_Finding_Changes_After_The_Request_Was_Written(PublishKind kind)
    {
        await StartAsync(kind);
        var patch = await ProposeAsync();
        await ApproveAsync(patch);
        _server.After = _ => _server.Requests.Count == 1 ? Results.StatusCode(502) : null;
        await SendAsync();
        _server.After = null;
        await ChangeFindingAsync();
        _pipeline.Time.Advance(TimeSpan.FromHours(1));

        var sent = (await SendAsync())!;

        Assert.Equal(PatchStatus.Blocked, sent.Status);
        Assert.Contains("withdraw the patch", sent.Reason, StringComparison.Ordinal);
        await WithdrawAsync(patch);
        Assert.Equal(PatchStatus.Withdrawn, (await SendAsync())!.Status);
        Assert.Equal("closed", Assert.Single(_server.Requests).State);
        Assert.Equal([SyntheticRepository.Branch], _server.Branches.Keys);
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task Should_Leave_The_Request_Of_A_Fork_Alone_When_Its_Branch_Has_The_Same_Name(PublishKind kind)
    {
        await StartAsync(kind);
        var patch = await ProposeAsync();
        _server.Requests.Add(new GitServer.Request { Number = 1, Branch = patch.Branch, Base = SyntheticRepository.Branch, Title = "x", Text = "x", IsDraft = false, IsFork = true });

        await ApproveAsync(patch);
        Assert.EndsWith("/2", (await SendAsync())!.Url, StringComparison.Ordinal);
        await WithdrawAsync(patch);
        await SendAsync();

        Assert.Equal(["open", "closed"], _server.Requests.Select(static item => item.State));
    }

    [Fact]
    public async Task Should_Need_A_New_Approval_When_The_Request_Would_Go_To_Another_Branch()
    {
        await StartAsync(PublishKind.GitHub);
        var patch = await ProposeAsync();
        await ApproveAsync(patch);
        _server.Branches["release"] = _commit.Value;
        await ChangeBranchAsync("release");

        Assert.Equal(PatchStatus.Blocked, (await SendAsync())!.Status);
        Assert.Empty(_server.Writes);

        // But what is outside already can still be taken back.
        await ChangeBranchAsync(SyntheticRepository.Branch);
        await AskAsync((patches, ct) => patches.RetryAsync(Admin, new RetryPatch(Key(), TestData.Shop, patch.Id), ct));
        Assert.Equal(PatchStatus.Published, (await SendAsync())!.Status);
        await ChangeBranchAsync("release");
        await WithdrawAsync(patch);
        Assert.Equal(PatchStatus.Withdrawn, (await SendAsync())!.Status);
        Assert.Equal("closed", Assert.Single(_server.Requests).State);
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task Should_Change_Nothing_When_The_Patch_Is_Merged_Already(PublishKind kind)
    {
        await StartAsync(kind);
        var patch = await PublishAsync();
        _server.Requests[0].State = "merged";
        _server.Writes.Clear();
        await WithdrawAsync(patch);

        var sent = (await SendAsync())!;

        Assert.Equal(PatchStatus.Published, sent.Status);
        Assert.Contains("merged already", sent.Reason, StringComparison.Ordinal);
        Assert.Empty(_server.Writes);
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task Should_Block_When_The_Project_Became_Public(PublishKind kind)
    {
        await StartAsync(kind);
        var patch = await ProposeAsync();
        await ApproveAsync(patch);
        _server.IsPublic = true;

        Assert.Equal(PatchStatus.Blocked, (await SendAsync())!.Status);
        Assert.Empty(_server.Writes);

        _server.IsPublic = false;
        await AskAsync((patches, ct) => patches.RetryAsync(Admin, new RetryPatch(Key(), TestData.Shop, patch.Id), ct));
        Assert.Equal(PatchStatus.Published, (await SendAsync())!.Status);
    }

    [Fact]
    public async Task Should_Open_An_Ordinary_Request_When_The_Server_Has_No_Drafts()
    {
        await StartAsync(PublishKind.GitHub);
        _server.HasDrafts = false;

        await PublishAsync();

        Assert.False(Assert.Single(_server.Requests).IsDraft);
    }

    [Fact]
    public async Task Should_Refuse_Everybody_Who_May_Not_When_A_Patch_Is_Asked_For_Or_Approved()
    {
        await StartAsync(PublishKind.GitHub);
        await Assert.ThrowsAsync<AccessForbiddenException>(() => RequestAsync(Reviewer));
        await Assert.ThrowsAsync<ObjectNotFoundException>(() => RequestAsync(Operator with { Grants = [new WorkspaceGrant { Workspace = TestData.Shop, Repositories = new HashSet<RepositoryId> { RepositoryId.Parse("orders-api") } }] }));
        var patch = await ProposeAsync();

        await Assert.ThrowsAsync<AccessForbiddenException>(() => ApproveAsync(patch, Operator));
        await Assert.ThrowsAsync<AccessForbiddenException>(() => AskAsync((patches, ct) => patches.WithdrawAsync(Operator, new WithdrawPatch(Key(), TestData.Shop, patch.Id), ct)));
        Assert.Contains("another content", (await Assert.ThrowsAsync<InvalidCommandException>(() => ApproveAsync(patch with { ContentHash = new string('0', 64) }))).Message, StringComparison.Ordinal);

        Assert.Null(await SendAsync());
        Assert.Empty(_server.Writes);
    }

    [Theory]
    [InlineData("still fails", PatchCheck.StillFails)]
    [InlineData("no sandbox", PatchCheck.NotTested)]
    [InlineData("other failure", PatchCheck.Inconclusive)]
    public async Task Should_Only_Show_The_Patch_When_The_Test_Does_Not_Prove_It(string scenario, PatchCheck expected)
    {
        await StartAsync(PublishKind.GitHub);
        _sandbox.Scenario = scenario;

        var patch = await ProposeAsync();

        Assert.Equal((PatchStatus.Proposed, expected, false), (patch.Status, patch.Check, patch.CanBeApproved));
        Assert.Contains("that a test has shown to work", (await Assert.ThrowsAsync<InvalidCommandException>(() => ApproveAsync(patch))).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Should_Pay_Nobody_When_The_Branch_Moved_Before_The_Run()
    {
        await StartAsync(PublishKind.GitHub);
        await RequestAsync(Operator);
        await _pipeline.CommitAsync("orders-web", "README.md", "newer\n", Ct);

        await _pipeline.WorkAsync(Ct);

        Assert.Equal(PatchStatus.Outdated, Assert.Single((await ListAsync()).Items).Status);
        Assert.Empty(await _pipeline.QueryAsync(static database => database.Executions.Where(static row => row.Prompt == "repair"), Ct));
    }

    [Fact]
    public async Task Should_Refuse_When_The_Request_Does_Not_Fit()
    {
        await StartAsync(PublishKind.GitHub);
        await Assert.ThrowsAsync<InvalidCommandException>(() => RequestAsync(Operator, CommitSha.Parse(new string('a', 40))));
        await RequestAsync(Operator);
        Assert.Equal("A patch for this finding is being written.", (await Assert.ThrowsAsync<InvalidCommandException>(() => RequestAsync(Operator))).Message);
        Assert.Equal("A patch for this finding is being written.", (await ListAsync()).Problem);

        await _pipeline.DoAsync<RunCommands, RunReference>(async (runs, ct) => await runs.CancelAsync(Operator, new CancelRun(Key(), TestData.Shop, (await ListAsync()).Items[0].RunId), ct), Ct);

        var lost = await ListAsync();
        Assert.Equal((null, PatchStatus.Failed, "Cancelled by request."), (lost.Problem, lost.Items[0].Status, lost.Items[0].Reason));
    }

    [Fact]
    public async Task Should_Not_Publish_When_The_Finding_Or_The_Settings_Changed_After_The_Approval()
    {
        await StartAsync(PublishKind.GitHub);
        var patch = await ProposeAsync();
        await ApproveAsync(patch);
        await ApplyAsync(static repair => repair with { Publish = repair.Publish! with { Project = "example/other" } });
        Assert.Equal(PatchStatus.Blocked, (await SendAsync())!.Status);
        await ApplyAsync(static repair => repair);
        await AskAsync((patches, ct) => patches.RetryAsync(Admin, new RetryPatch(Key(), TestData.Shop, patch.Id), ct));
        await ChangeFindingAsync();

        // An earlier attempt has begun, so nobody claims that nothing is outside.
        Assert.Equal(PatchStatus.Blocked, (await SendAsync())!.Status);

        Assert.Empty(_server.Writes);
    }

    [Theory]
    [InlineData(PatchObstacle.FindingChanged, "finding has changed")]
    [InlineData(PatchObstacle.OtherPlace, "settings do not allow")]
    [InlineData(PatchObstacle.AnotherPublished, "published already")]
    [InlineData(PatchObstacle.Expired, "Ask for another one")]
    public async Task Should_Not_Offer_The_Patch_When_The_Approval_Would_Be_Refused(PatchObstacle obstacle, string message)
    {
        await StartAsync(PublishKind.GitHub);
        var patch = await ProposeAsync();
        Assert.Equal([_finding.Id], await WaitingAsync());

        switch (obstacle)
        {
            case PatchObstacle.FindingChanged:
                await ChangeFindingAsync();
                break;
            case PatchObstacle.OtherPlace:
                await ApplyAsync(static repair => repair with { Publish = repair.Publish! with { Project = "example/other" } });
                break;
            case PatchObstacle.AnotherPublished:
                await ApproveAsync(await ProposeAsync());
                break;
            default:
                _pipeline.Time.Advance(TimeSpan.FromDays(7));
                break;
        }

        var view = (await ListAsync()).Items.Single(item => item.Id == patch.Id);
        Assert.Equal((false, obstacle), (view.CanBeApproved, view.Obstacle));
        Assert.Empty(await WaitingAsync());
        Assert.Contains(message, (await Assert.ThrowsAsync<InvalidCommandException>(() => ApproveAsync(patch))).Message, StringComparison.Ordinal);

        Task<IReadOnlyList<Guid>> WaitingAsync() => AskAsync(static (patches, ct) => patches.ListWaitingAsync(Viewer, TestData.Shop, ct));
    }

    [Fact]
    public async Task Should_Allow_Nothing_When_The_Settings_Do_Not_Mention_Repairs()
    {
        await StartAsync(PublishKind.GitHub, repair: null);
        Assert.Contains("do not allow repairs", (await ListAsync()).Problem, StringComparison.Ordinal);
        await Assert.ThrowsAsync<InvalidCommandException>(() => RequestAsync(Operator));

        await ApplyAsync(static _ => new RepairSettings());
        var patch = await ProposeAsync();

        Assert.Equal((PatchCheck.Repaired, null, false), (patch.Check, patch.Destination, patch.CanBeApproved));
        await Assert.ThrowsAsync<InvalidCommandException>(() => ApproveAsync(patch));
    }

    [Fact]
    public async Task Should_Not_Count_As_An_Audit_When_Only_A_Repair_Was_Written()
    {
        await StartAsync(PublishKind.GitHub);
        var before = await _pipeline.QueryAsync(static database => database.FindingOccurrences, Ct);

        var patch = await ProposeAsync();

        var run = Assert.Single(await _pipeline.QueryAsync(database => database.Runs.Where(row => row.Id == patch.RunId), Ct));
        Assert.Equal((RunStatus.Succeeded, patch.Id), (run.Status, run.Repair));
        Assert.Equal([RunStage.Acquire, RunStage.Repair, RunStage.Repair], (await _pipeline.QueryAsync(database => database.Tasks.Where(row => row.RunId == run.Id), Ct)).Select(static item => item.Stage).Order());
        Assert.Equal(before.Count, (await _pipeline.QueryAsync(static database => database.FindingOccurrences, Ct)).Count);
        Assert.Empty(await _pipeline.QueryAsync(database => database.Reports.Where(row => row.RunId == run.Id), Ct));
        // Without the patch and with it.
        Assert.Equal(3, _sandbox.Runs);
    }

    private static AccessContext Viewer => Caller(Role.Viewer);

    private static AccessContext Reviewer => Caller(Role.Reviewer);

    private static AccessContext Operator => Caller(Role.Operator);

    private static AccessContext Admin => Caller(Role.Admin);

    private static AccessContext Caller(Role role) =>
        new() { Actor = role.ToString().ToLowerInvariant(), Role = role, Channel = AccessChannel.Rest, Grants = [new WorkspaceGrant { Workspace = TestData.Shop }] };

    private static string Key() => Guid.NewGuid().ToString();

    private Task StartAsync(PublishKind kind) => StartAsync(kind, static server => new RepairSettings { Publish = server.Settings });

    private async Task StartAsync(PublishKind kind, Func<GitServer, RepairSettings>? repair)
    {
        await _server.DisposeAsync();
        _server = new GitServer(kind);
        await System.IO.File.WriteAllTextAsync(_secrets.Combine("git"), GitServer.Token, Ct);
        await _server.StartAsync(Ct);
        _pipeline = await AuditPipeline.CreateAsync(
            postgres, Ct, ReproductionTests.WithTests,
            services => services.AddScoped<CommandExecutor>().AddScoped<RunCommands>().AddScoped<Patches>()
                .AddIntegrations(new IntegrationOptions { SecretsDirectory = _secrets.Path, PrivateHosts = [_server.Host] }, new PortalAddress(null))
                .Replace(ServiceDescriptor.Singleton<ITestSandbox>(_sandbox)));
        await _pipeline.MoveAsync("orders-web", "baseline", Ct);
        await _server.LoadAsync(_pipeline.Repository("orders-web"), Ct);
        if (repair is not null)
        {
            await ApplyAsync(_ => repair(_server));
        }

        await _pipeline.RunAsync(Ct, repositories: "orders-web");
        _finding = Assert.Single(await _pipeline.QueryAsync(static database => database.Findings.Where(static row => row.Rule == "reliability.stale-response"), Ct));
        _commit = CommitSha.Parse(_pipeline.Commit("orders-web", "baseline"));
    }

    private Task ApplyAsync(Func<RepairSettings, RepairSettings> change) => _pipeline.DoAsync<ISettingsStore, bool>(
        async (store, ct) =>
        {
            var settings = (await store.FindAsync(TestData.Shop, ct))!;
            return await store.ApplyAsync(
                settings with { Repositories = [.. settings.Repositories.Select(item => item.Id.Value == "orders-web" ? item with { Repair = change(new RepairSettings { Publish = _server.Settings }) } : item)] }, ct);
        },
        Ct);

    private Task<int> ChangeFindingAsync() => _pipeline.DoAsync<AuditMeshDbContext, int>(
        (database, ct) => database.Findings.Where(row => row.Id == _finding.Id).ExecuteUpdateAsync(static set => set.SetProperty(static row => row.Version, static row => row.Version + 1), ct), Ct);

    private Task ChangeBranchAsync(string branch) => _pipeline.DoAsync<ISettingsStore, bool>(
        async (store, ct) =>
        {
            var settings = (await store.FindAsync(TestData.Shop, ct))!;
            return await store.ApplyAsync(settings with { Repositories = [.. settings.Repositories.Select(item => item.Id.Value == "orders-web" ? item with { Branch = branch } : item)] }, ct);
        },
        Ct);

    private Task<T> AskAsync<T>(Func<Patches, CancellationToken, Task<T>> action) => _pipeline.DoAsync(action, Ct);

    private Task<FindingPatches> ListAsync() => AskAsync((patches, ct) => patches.ListAsync(Viewer, TestData.Shop, _finding.Id, ct));

    private Task<PatchView> RequestAsync(AccessContext access, CommitSha? commit = null) =>
        AskAsync((patches, ct) => patches.RequestAsync(access, new RequestPatch(Key(), TestData.Shop, _finding.Id, commit ?? _commit), ct));

    private async Task<PatchView> ProposeAsync()
    {
        _pipeline.Time.Advance(TimeSpan.FromMinutes(1));
        var patch = await RequestAsync(Operator);
        await _pipeline.WorkAsync(Ct);
        return (await ListAsync()).Items.Single(item => item.Id == patch.Id);
    }

    private Task<PatchView> ApproveAsync(PatchView patch, AccessContext? access = null) =>
        AskAsync((patches, ct) => patches.ApproveAsync(access ?? Admin, new ApprovePatch(Key(), TestData.Shop, patch.Id, patch.ContentHash!), ct));

    private Task<PatchView> WithdrawAsync(PatchView patch) => AskAsync((patches, ct) => patches.WithdrawAsync(Admin, new WithdrawPatch(Key(), TestData.Shop, patch.Id, "The owner repairs it."), ct));

    private async Task<PatchView> PublishAsync()
    {
        var patch = await ProposeAsync();
        await ApproveAsync(patch);
        Assert.Equal(PatchStatus.Published, (await SendAsync())!.Status);
        return patch;
    }

    private Task<Patch?> SendAsync() => _pipeline.DoAsync<PatchSender, Patch?>(static (sender, ct) => sender.SendNextAsync(ct), Ct);
}
