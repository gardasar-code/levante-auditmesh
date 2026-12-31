using Levante.AuditMesh.Application.Access;
using Levante.AuditMesh.Application.Commands;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Domain.Access;

namespace Levante.AuditMesh.Application.Agents;

/// <summary>Versions of the programs of agents. The executor installs and rehearses them (ADR-018), here is only the request.</summary>
public interface IAgentVersions
{
    /// <summary>Asks for another version and does not wait for it.</summary>
    /// <param name="provider">Name of the provider.</param>
    /// <param name="version">Null: the newest compatible one.</param>
    /// <param name="ct">Cancellation.</param>
    /// <exception cref="AgentVersionException">The executor refused or did not answer.</exception>
    Task UpdateAsync(string provider, string? version, CancellationToken ct);

    /// <exception cref="AgentVersionException">The executor refused or did not answer.</exception>
    Task RollBackAsync(string provider, CancellationToken ct);
}

public sealed class AgentVersionException(string message, Exception? inner = null) : Exception(message, inner);

/// <param name="IdempotencyKey">Chosen by the caller.</param>
/// <param name="Provider">Name of the provider.</param>
/// <param name="Version">Null: the newest compatible one.</param>
public sealed record UpdateProvider(string IdempotencyKey, string Provider, string? Version) : ICommand
{
    public static string Name => "provider.update";

    public string Subject => ProviderCommands.Subject(Provider);

    public void Authorize(AccessContext access) => access.DemandInstallation(AccessRight.Administer);
}

public sealed record RollBackProvider(string IdempotencyKey, string Provider) : ICommand
{
    public static string Name => "provider.rollback";

    public string Subject => ProviderCommands.Subject(Provider);

    public void Authorize(AccessContext access) => access.DemandInstallation(AccessRight.Administer);
}

public sealed record ProviderRequest(string Provider, string? Version);

public sealed class ProviderCommands(CommandExecutor executor, IAgentVersions versions)
{
    /// <summary>Beginning of the subjects that belong to the installation. An id of a workspace has no colon.</summary>
    public const string SubjectPrefix = "provider:";

    /// <summary>The text of a caller gets into the audit trail only when it is a known name.</summary>
    public static string Subject(string provider) => SubjectPrefix + (SettingsNormalizer.Providers.Contains(provider) ? provider : "unknown");

    public Task<ProviderRequest> UpdateAsync(AccessContext access, UpdateProvider command, CancellationToken ct) => executor.ExecuteAsync(
        access,
        command,
        async (request, token) =>
        {
            DemandKnown(request.Provider);
            await versions.UpdateAsync(request.Provider, request.Version, token);
            return new ProviderRequest(request.Provider, request.Version);
        },
        ct);

    public Task<ProviderRequest> RollBackAsync(AccessContext access, RollBackProvider command, CancellationToken ct) => executor.ExecuteAsync(
        access,
        command,
        async (request, token) =>
        {
            DemandKnown(request.Provider);
            await versions.RollBackAsync(request.Provider, token);
            return new ProviderRequest(request.Provider, null);
        },
        ct);

    private static void DemandKnown(string provider)
    {
        if (!SettingsNormalizer.Providers.Contains(provider))
        {
            throw new ObjectNotFoundException();
        }
    }
}
