using Levante.AuditMesh.Application.Access;
using Levante.AuditMesh.Application.Commands;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Access;

namespace Levante.AuditMesh.Tests.Unit.Commands;

public sealed class CommandExecutorTests
{
    private readonly MemoryJournal _journal = new();
    private readonly CommandExecutor _executor;
    private int _calls;

    public CommandExecutorTests() => _executor = new CommandExecutor(_journal, TimeProvider.System);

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
    public void Should_Refuse_When_The_Object_Changed_After_It_Was_Read()
    {
        VersionConflictException.ThrowIfDifferent(3, 3);

        Assert.Equal(4, Assert.Throws<VersionConflictException>(static () => VersionConflictException.ThrowIfDifferent(3, 4)).Actual);
    }

    private Task<int> RunAsync(Role role, Rename command) => _executor.ExecuteAsync(
        new AccessContext
        {
            Actor = "tester",
            Role = role,
            Channel = AccessChannel.Mcp,
            Grants = [new WorkspaceGrant { Workspace = WorkspaceId.Parse("shop") }],
        },
        command,
        (_, _) => Task.FromResult(++_calls),
        TestContext.Current.CancellationToken);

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
