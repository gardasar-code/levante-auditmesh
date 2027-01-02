using Levante.AuditMesh.Application.Access;
using Levante.AuditMesh.Application.Commands;
using Levante.AuditMesh.Application.Reports;
using Levante.AuditMesh.Application.Security;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Access;
using Levante.AuditMesh.Domain.Runs;
using Levante.AuditMesh.Domain.Workspaces;

namespace Levante.AuditMesh.Application.Context;

public interface IConnectionStore
{
    /// <summary>Only servers somebody has decided about.</summary>
    Task<IReadOnlyList<ConnectionState>> ListAsync(WorkspaceId workspace, CancellationToken ct);

    /// <summary>Adds version 1 or replaces the version before.</summary>
    Task SaveAsync(ConnectionState state, CancellationToken ct);

    /// <summary>Questions since a moment, by server.</summary>
    Task<IReadOnlyDictionary<string, ConnectionCalls>> CountCallsAsync(WorkspaceId workspace, DateTimeOffset since, CancellationToken ct);
}

/// <summary>Stops an external server at once, also for audits that already run, or lets it work again as far as the settings allow.</summary>
public sealed record SuspendConnection(string IdempotencyKey, WorkspaceId Workspace, string Server, bool Suspended, long ExpectedVersion) : ICommand
{
    public static string Name => "connection.suspend";

    public string Subject => $"{Workspace}/{Server}";

    string? ICommand.Detail => Suspended ? "suspended" : "continued";

    public void Authorize(AccessContext access) => access.DemandWholeWorkspace(AccessRight.Administer, Workspace);
}

/// <summary>Asks a server what it offers. It uses the credential of the server, so it is recorded.</summary>
public sealed record ProbeConnection(string IdempotencyKey, WorkspaceId Workspace, string Server) : ICommand
{
    public static string Name => "connection.probe";

    public string Subject => $"{Workspace}/{Server}";

    public void Authorize(AccessContext access) => access.DemandWholeWorkspace(AccessRight.Administer, Workspace);
}

public sealed record ConnectionCalls(int Received, int Denied, int Unavailable, int Skipped, DateTimeOffset? LastAt);

public sealed record ConnectionView
{
    public required string Id { get; init; }

    public required string Url { get; init; }

    /// <summary>In the settings.</summary>
    public required bool Enabled { get; init; }

    /// <summary>By an administrator. It wins over the settings.</summary>
    public required bool Suspended { get; init; }

    public required long Version { get; init; }

    /// <summary>Only whether there is one. Neither its value nor its name is shown.</summary>
    public required bool HasCredential { get; init; }

    /// <summary>What it knows, and with it what it can be asked.</summary>
    public required ContextKind Kind { get; init; }

    /// <summary>The approved version of the server. Null: any.</summary>
    public required string? ServerVersion { get; init; }

    public required string? License { get; init; }

    /// <summary>The last day of the approval, in UTC. Null: it has no end.</summary>
    public required DateOnly? ApprovedUntil { get; init; }

    /// <summary>The approval has ended, and the server is not asked.</summary>
    public required bool Expired { get; init; }

    /// <summary>Repositories it can be asked about. Empty: all of the workspace.</summary>
    public required IReadOnlyList<RepositoryId> Repositories { get; init; }

    /// <summary>Names of the values that leave the installation, for example <c>commit</c>.</summary>
    public required IReadOnlyList<string> Sends { get; init; }

    public required int MaxCallsPerRun { get; init; }

    public required IReadOnlyList<ApprovedCapability> Approved { get; init; }

    /// <summary>Questions of the last 30 days. Null: none.</summary>
    public required ConnectionCalls? Calls { get; init; }
}

public sealed record ApprovedCapability(string Name, bool IsTool, string Digest);

public enum CapabilityApproval
{
    None,
    Approved,

    /// <summary>It was approved with another description, so it is not called.</summary>
    Changed,

    /// <summary>It is approved, and the server does not offer it.</summary>
    Missing,
}

/// <param name="Name">Name of a tool or the template of a resource.</param>
/// <param name="IsTool">Otherwise it is a resource.</param>
/// <param name="ReadOnly">The server says that it changes nothing. Others cannot be approved.</param>
/// <param name="Digest">What the settings have to name.</param>
/// <param name="Description">Text of the server, shortened. It is data.</param>
/// <param name="Approval">Compared with the settings.</param>
public sealed record OfferedCapability(string Name, bool IsTool, bool ReadOnly, string Digest, string? Description, CapabilityApproval Approval);

/// <param name="At">When it was asked.</param>
/// <param name="Problem">Why there is no answer, in our own words.</param>
/// <param name="ServerVersion">As the server says itself. The settings have to name it when they name a version.</param>
/// <param name="Offered">What the server offers, and what is approved but missing.</param>
public sealed record ConnectionProbe(DateTimeOffset At, string? Problem, string? ServerVersion, IReadOnlyList<OfferedCapability> Offered);

public sealed record ConnectionStatus(string Id, bool Suspended, long Version);

public sealed class Connections(CommandExecutor executor, ISettingsStore settings, IConnectionStore store, IContextGateway gateway, TimeProvider time)
{
    private const int MaxDescription = 500;
    private const int MaxOffered = 200;

    public async Task<IReadOnlyList<ConnectionView>> ListAsync(AccessContext access, WorkspaceId workspace, CancellationToken ct)
    {
        access.DemandWholeWorkspace(AccessRight.Administer, workspace);
        var current = await settings.FindAsync(workspace, ct) ?? throw new ObjectNotFoundException();
        var states = (await store.ListAsync(workspace, ct)).ToDictionary(static item => item.Server);
        var calls = await store.CountCallsAsync(workspace, time.GetUtcNow().AddDays(-30), ct);
        return
        [
            .. current.ContextServers.Select(item => new ConnectionView
            {
                Id = item.Id,
                Url = item.Url,
                Enabled = item.Enabled,
                Suspended = states.GetValueOrDefault(item.Id)?.Suspended ?? false,
                Version = states.GetValueOrDefault(item.Id)?.Version ?? 0,
                HasCredential = item.CredentialsRef is not null,
                Kind = item.Kind,
                ServerVersion = item.Version,
                License = item.License,
                ApprovedUntil = item.ApprovedUntil,
                Expired = item.IsExpired(time.GetUtcNow()),
                Repositories = item.Repositories,
                Sends = [.. ContextArguments.Find(item.Capabilities.SelectMany(static capability => capability.Arguments.Values)).Order(StringComparer.Ordinal)],
                MaxCallsPerRun = item.MaxCallsPerRun,
                Approved = [.. item.Capabilities.Select(static capability => new ApprovedCapability(capability.Name, capability.Tool is not null, capability.Digest))],
                Calls = calls.GetValueOrDefault(item.Id),
            }),
        ];
    }

    public Task<ConnectionStatus> SuspendAsync(AccessContext access, SuspendConnection command, CancellationToken ct) => executor.ExecuteAsync(
        access,
        command,
        async (request, token) =>
        {
            await FindAsync(request.Workspace, request.Server, token);
            var version = (await store.ListAsync(request.Workspace, token)).FirstOrDefault(item => item.Server == request.Server)?.Version ?? 0;
            VersionConflictException.ThrowIfDifferent(request.ExpectedVersion, version);
            await store.SaveAsync(new ConnectionState { Workspace = request.Workspace, Server = request.Server, Suspended = request.Suspended, Version = version + 1 }, token);
            return new ConnectionStatus(request.Server, request.Suspended, version + 1);
        },
        ct);

    public Task<ConnectionProbe> ProbeAsync(AccessContext access, ProbeConnection command, CancellationToken ct) => executor.ExecuteAsync(
        access,
        command,
        async (request, token) =>
        {
            var server = await FindAsync(request.Workspace, request.Server, token);
            var now = time.GetUtcNow();
            try
            {
                var offer = await gateway.DiscoverAsync(server, token);
                return new ConnectionProbe(now, null, offer.Version is { } version ? PlainText.Clean(version) : null, Compare(server, offer.Capabilities));
            }
            catch (ContextException exception)
            {
                return new ConnectionProbe(now, exception.Message, null, []);
            }
        },
        ct);

    private static IReadOnlyList<OfferedCapability> Compare(ContextServerSettings server, IReadOnlyList<ContextCapability> offered)
    {
        var approved = server.Capabilities.ToDictionary(static item => (item.Tool is not null, item.Name), static item => item.Digest);
        return
        [
            .. approved.Where(item => !offered.Any(found => (found.IsTool, found.Name) == item.Key))
                .Select(static item => new OfferedCapability(item.Key.Name, item.Key.Item1, ReadOnly: true, item.Value, null, CapabilityApproval.Missing)),
            .. offered.Take(MaxOffered).Select(item => new OfferedCapability(
                item.Name, item.IsTool, item.ReadOnly, item.Digest, Shorten(item.Description),
                !approved.TryGetValue((item.IsTool, item.Name), out var digest) ? CapabilityApproval.None
                : digest == item.Digest ? CapabilityApproval.Approved : CapabilityApproval.Changed)),
        ];
    }

    private static string? Shorten(string? text) => text is null ? null : Redactor.Redact(text.Length > MaxDescription ? text[..MaxDescription] + "…" : text);

    private async Task<ContextServerSettings> FindAsync(WorkspaceId workspace, string server, CancellationToken ct) =>
        (await settings.FindAsync(workspace, ct))?.ContextServers.FirstOrDefault(item => item.Id == server) ?? throw new ObjectNotFoundException();
}
