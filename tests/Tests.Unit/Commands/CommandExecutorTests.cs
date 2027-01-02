using Levante.AuditMesh.Application.Access;
using Levante.AuditMesh.Application.Commands;
using Levante.AuditMesh.Application.Queries;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Access;

namespace Levante.AuditMesh.Tests.Unit.Commands;

public sealed class CommandExecutorTests
{
    private readonly MemoryJournal _journal = new();
    private readonly MemoryApprovals _approvals = new();
    private readonly ManualTime _time = new();
    private readonly CommandExecutor _executor;
    private int _calls;

    public CommandExecutorTests() => _executor = new CommandExecutor(_journal, new ApprovalGate(_approvals, _time), _time);

    [Fact]
    public async Task Should_Record_The_Actor_When_A_Command_Is_Accepted()
    {
        Assert.Equal(1, await RunAsync(Role.Operator, new Rename("key", "first")));

        var entry = Assert.Single(_journal.Audit);
        Assert.Equal(("tester", "rename", "shop", AuditOutcome.Accepted), (entry.Actor, entry.Command, entry.Subject, entry.Outcome));
    }

    [Theory]
    [InlineData(Role.Viewer, "shop", typeof(AccessForbiddenException))]
    [InlineData(Role.Admin, "other", typeof(ObjectNotFoundException))]
    public async Task Should_Not_Run_But_Record_When_The_Caller_Is_Not_Allowed(Role role, string workspace, Type expected)
    {
        await Assert.ThrowsAsync(expected, () => RunAsync(role, new Rename("key", "first", workspace)));

        Assert.Equal(0, _calls);
        Assert.Equal(AuditOutcome.Denied, Assert.Single(_journal.Audit).Outcome);
        Assert.Empty(_journal.Records);
    }

    [Fact]
    public async Task Should_Return_The_First_Result_When_The_Request_Is_Repeated()
    {
        var first = await RunAsync(Role.Operator, new Rename("key", "first"));
        var second = await RunAsync(Role.Operator, new Rename("key", "first"));

        Assert.Equal(first, second);
        Assert.Equal(1, _calls);
        Assert.Single(_journal.Audit);
    }

    [Fact]
    public async Task Should_Refuse_When_The_Key_Is_Reused_For_Another_Request()
    {
        await RunAsync(Role.Operator, new Rename("key", "first"));

        await Assert.ThrowsAsync<IdempotencyConflictException>(() => RunAsync(Role.Operator, new Rename("key", "second")));
        Assert.Equal(1, _calls);
    }

    [Fact]
    public async Task Should_Check_The_Access_Again_When_A_Repeated_Caller_Lost_The_Role()
    {
        await RunAsync(Role.Operator, new Rename("key", "first"));

        await Assert.ThrowsAsync<AccessForbiddenException>(() => RunAsync(Role.Viewer, new Rename("key", "first")));
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("a\nb")]
    public async Task Should_Refuse_When_The_Key_Is_Not_Usable(string key)
    {
        await Assert.ThrowsAsync<InvalidCommandException>(() => RunAsync(Role.Operator, new Rename(key, "first")));
        Assert.Equal(0, _calls);
    }

    [Fact]
    public async Task Should_Run_Once_When_A_Person_Approved_The_Request()
    {
        var command = new Order("key", "a password=synthetic-value-123456");
        await Assert.ThrowsAsync<ApprovalRequiredException>(() => AskAsync(command));
        await Assert.ThrowsAsync<ApprovalRequiredException>(() => AskAsync(command));
        Assert.Equal(0, _calls);
        Assert.Equal(AuditOutcome.Waiting, Assert.Single(_journal.Audit).Outcome);
        var request = Assert.Single(_approvals.Items);
        Assert.Equal((ApprovalStatus.Waiting, "order", "tester", AccessRight.ManageRuns), (request.Status, request.Command, request.Requester, request.Right));
        Assert.DoesNotContain("synthetic-value", request.Content, StringComparison.Ordinal);
        Assert.DoesNotContain("idempotencyKey", request.Content, StringComparison.Ordinal);

        await DecideAsync("reviewer", approved: true);

        Assert.Equal(1, await AskAsync(command));
        Assert.Equal(1, await AskAsync(command));
        Assert.Equal(1, _calls);
        Assert.Equal(ApprovalStatus.Used, Assert.Single(_approvals.Items).Status);

        // Neither another content nor another key is covered.
        await Assert.ThrowsAsync<IdempotencyConflictException>(() => AskAsync(command with { Title = "other" }));
        await Assert.ThrowsAsync<ApprovalRequiredException>(() => AskAsync(command with { IdempotencyKey = "next" }));
        Assert.Equal(1, _calls);
    }

    [Fact]
    public async Task Should_Never_Run_When_The_Person_Refused()
    {
        await Assert.ThrowsAsync<ApprovalRequiredException>(() => AskAsync(new Order("key", "first")));
        await DecideAsync("reviewer", approved: false);

        Assert.Contains("refused", (await Assert.ThrowsAsync<AccessForbiddenException>(() => AskAsync(new Order("key", "first")))).Message);
        await Assert.ThrowsAsync<InvalidCommandException>(() => DecideAsync("reviewer", approved: true));
        Assert.Equal(0, _calls);
    }

    [Fact]
    public async Task Should_Tell_The_Client_Why_When_The_Person_Gave_A_Reason()
    {
        await Assert.ThrowsAsync<ApprovalRequiredException>(() => AskAsync(new Order("key", "first")));
        await Assert.ThrowsAsync<InvalidCommandException>(() => DecideAsync("reviewer", approved: true, reason: "Good."));
        await Assert.ThrowsAsync<InvalidCommandException>(() => DecideAsync("reviewer", approved: false, reason: " "));

        var view = await DecideAsync("reviewer", approved: false, reason: "Too early, password=synthetic-value-123456");

        var message = (await Assert.ThrowsAsync<AccessForbiddenException>(() => AskAsync(new Order("key", "first")))).Message;
        Assert.Contains("The reason: Too early", message, StringComparison.Ordinal);
        Assert.DoesNotContain("synthetic-value", message + view.Reason, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, 61)]
    [InlineData(true, 16)]
    public async Task Should_Need_A_New_Request_When_The_Time_Is_Over(bool approved, int minutes)
    {
        await Assert.ThrowsAsync<ApprovalRequiredException>(() => AskAsync(new Order("key", "first")));
        if (approved)
        {
            await DecideAsync("reviewer", approved: true);
        }

        _time.Now += TimeSpan.FromMinutes(minutes);

        Assert.Contains("new idempotency key", (await Assert.ThrowsAsync<ApprovalRequiredException>(() => AskAsync(new Order("key", "first")))).Message);
        await Assert.ThrowsAsync<InvalidCommandException>(() => DecideAsync("reviewer", approved: true));
        Assert.Equal(0, _calls);
    }

    [Fact]
    public async Task Should_Not_Decide_When_The_Caller_Asked_Or_Lacks_The_Right()
    {
        await Assert.ThrowsAsync<ApprovalRequiredException>(() => AskAsync(new Order("key", "first")));

        await Assert.ThrowsAsync<AccessForbiddenException>(() => DecideAsync("tester", approved: true));
        await Assert.ThrowsAsync<AccessForbiddenException>(() => DecideAsync("reviewer", approved: true, Role.Reviewer));
        await Assert.ThrowsAsync<AccessForbiddenException>(() => DecideAsync("reviewer", approved: true, repository: "orders-api"));
        Assert.Equal(ApprovalStatus.Waiting, Assert.Single(_approvals.Items).Status);
    }

    [Fact]
    public async Task Should_Stop_Asking_When_Too_Many_Requests_Wait()
    {
        for (var index = 0; index < ApprovalGate.MaxWaiting; index++)
        {
            await Assert.ThrowsAsync<ApprovalRequiredException>(() => AskAsync(new Order($"key-{index}", "first")));
        }

        await Assert.ThrowsAsync<InvalidCommandException>(() => AskAsync(new Order("last", "first")));
        // A command nobody can approve is closed and not open.
        await Assert.ThrowsAsync<AccessForbiddenException>(() => _executor.ExecuteAsync(
            Access("tester", Role.Operator) with { ApprovedCommands = new HashSet<string> { "rename" } }, new Rename("key", "first"), (_, _) => Task.FromResult(++_calls), Ct));
        Assert.Equal(0, _calls);
    }

    [Fact]
    public void Should_Refuse_When_The_Object_Changed_After_It_Was_Read()
    {
        VersionConflictException.ThrowIfDifferent(3, 3);

        Assert.Equal(4, Assert.Throws<VersionConflictException>(static () => VersionConflictException.ThrowIfDifferent(3, 4)).Actual);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static AccessContext Access(string actor, Role role, string? repository = null) => new()
    {
        Actor = actor,
        Role = role,
        Channel = AccessChannel.Mcp,
        Grants = [new WorkspaceGrant { Workspace = WorkspaceId.Parse("shop"), Repositories = repository is null ? null : new HashSet<RepositoryId> { RepositoryId.Parse(repository) } }],
    };

    private Task<int> RunAsync(Role role, Rename command) => _executor.ExecuteAsync(Access("tester", role), command, (_, _) => Task.FromResult(++_calls), Ct);

    private Task<int> AskAsync(Order command) => _executor.ExecuteAsync(
        Access("tester", Role.Operator) with { ApprovedCommands = new HashSet<string> { "order" } }, command, (_, _) => Task.FromResult(++_calls), Ct);

    private Task<ApprovalView> DecideAsync(string actor, bool approved, Role role = Role.Operator, string? repository = null, string? reason = null) => new Approvals(_executor, _approvals, _time).DecideAsync(
        Access(actor, role, repository), new DecideApproval(Guid.NewGuid().ToString(), WorkspaceId.Parse("shop"), _approvals.Items[0].Id, approved, reason), Ct);

    private sealed record Order(string IdempotencyKey, string Title) : IApprovable
    {
        public static string Name => "order";

        public WorkspaceId Workspace => WorkspaceId.Parse("shop");

        AccessRight IApprovable.Right => AccessRight.ManageRuns;

        public string Subject => "shop";

        public void Authorize(AccessContext access) => access.Demand(AccessRight.ManageRuns, Workspace);
    }

    private sealed class ManualTime : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2027, 1, 1, 0, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class MemoryApprovals : IApprovalStore
    {
        public List<ApprovalRequest> Items { get; } = [];

        public Task<ApprovalRequest?> FindAsync(CommandKey key, CancellationToken ct) =>
            Task.FromResult(Items.Find(item => (item.Requester, item.Command, item.IdempotencyKey) == (key.Actor, key.Command, key.IdempotencyKey)));

        public Task<ApprovalRequest?> FindAsync(WorkspaceId workspace, Guid id, CancellationToken ct) => Task.FromResult(Items.Find(item => item.Workspace == workspace && item.Id == id));

        public Task<IReadOnlyList<ApprovalRequest>> ListAsync(WorkspaceId workspace, bool waitingOnly, PageRequest page, CancellationToken ct) => throw new NotSupportedException();

        public Task<int> CountWaitingAsync(string requester, CancellationToken ct) => Task.FromResult(Items.Count(static item => item.Status == ApprovalStatus.Waiting));

        public Task AddAsync(ApprovalRequest request, CancellationToken ct)
        {
            Items.Add(request);
            return Task.CompletedTask;
        }

        public Task<bool> ChangeAsync(ApprovalRequest changed, ApprovalStatus expected, CancellationToken ct)
        {
            var index = Items.FindIndex(item => item.Id == changed.Id && item.Status == expected);
            if (index >= 0)
            {
                Items[index] = changed;
            }

            return Task.FromResult(index >= 0);
        }
    }

    private sealed record Rename(string IdempotencyKey, string Title, string Workspace = "shop") : ICommand
    {
        public static string Name => "rename";

        public string Subject => Workspace;

        public void Authorize(AccessContext access) => access.Demand(AccessRight.ManageRuns, WorkspaceId.Parse(Workspace));
    }

    private sealed class MemoryJournal : ICommandJournal
    {
        public Dictionary<CommandKey, CommandRecord> Records { get; } = [];

        public List<AuditEntry> Audit { get; } = [];

        public Task<T> InTransactionAsync<T>(CommandKey key, Func<CancellationToken, Task<T>> work, CancellationToken ct) => work(ct);

        public Task<CommandRecord?> FindAsync(CommandKey key, CancellationToken ct) =>
            Task.FromResult(Records.GetValueOrDefault(key));

        public Task AddAsync(CommandRecord record, CancellationToken ct)
        {
            Records.Add(record.Key, record);
            return Task.CompletedTask;
        }

        public Task AddAuditAsync(AuditEntry entry, CancellationToken ct)
        {
            Audit.Add(entry);
            return Task.CompletedTask;
        }
    }
}
