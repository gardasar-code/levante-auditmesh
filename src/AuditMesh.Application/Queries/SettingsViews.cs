using Levante.AuditMesh.Application.Access;
using Levante.AuditMesh.Application.Artifacts;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Publishing;

namespace Levante.AuditMesh.Application.Queries;

/// <summary>What the next audit works with, with all defaults. Addresses, paths and names of credentials stay in the settings file.</summary>
public sealed record SettingsView
{
    public required AgentChoice Agent { get; init; }

    /// <summary>Checks the statements of the others. Null: the same agent.</summary>
    public required AgentChoice? Verification { get; init; }

    /// <summary>Profiles that another agent works on.</summary>
    public required IReadOnlyList<ProfileAgent> ProfileAgents { get; init; }

    /// <summary>Of one audit.</summary>
    public required LimitSettings Limits { get; init; }

    /// <summary>How long new reports and evidence are kept.</summary>
    public required int EvidenceDays { get; init; }

    /// <summary>How long questions and answers of agents are kept for administrators. 0: they are not kept.</summary>
    public required int ExchangeDays { get; init; }

    public required IReadOnlyList<RepositoryPolicy> Repositories { get; init; }

    /// <summary>Who may upload results of tools. Empty, like the two lists below, for a caller who is limited to some repositories.</summary>
    public required IReadOnlyList<AlertSourceSettings> AlertSources { get; init; }

    public required IReadOnlyList<NotificationPolicy> Notifications { get; init; }

    public required IReadOnlyList<WebhookPolicy> Webhooks { get; init; }

    public static SettingsView From(WorkspaceSettings settings, AccessContext access, RetentionOptions retention)
    {
        var whole = access.VisibleRepositories(settings.Id) is null;
        return new SettingsView
        {
            Agent = settings.DefaultAgent,
            Verification = settings.Agents.Verification,
            ProfileAgents = [.. settings.Agents.Profiles.OrderBy(static item => item.Key, StringComparer.Ordinal).Select(static item => new ProfileAgent(item.Key, item.Value))],
            Limits = settings.Limits,
            EvidenceDays = retention.EvidenceDays,
            ExchangeDays = retention.ExchangeDays,
            Repositories =
            [
                .. settings.Repositories.Where(item => access.CanSee(settings.Id, item.Id)).Select(static item => new RepositoryPolicy(
                    item.Id, item.Branch, item.Profiles, item.Exclude, item.Tests?.Framework, item.Repair is not null, item.Repair?.Publish is not null)),
            ],
            AlertSources = whole ? settings.AlertSources : [],
            Notifications = whole ? [.. settings.Notifications.Select(static item => new NotificationPolicy(item.Id, item.Enabled, item.Events, item.Repositories))] : [],
            Webhooks = whole
                ? [.. settings.Webhooks.Select(static item => new WebhookPolicy(item.Id, item.Kind, item.Enabled, item.Repository, item.Events, item.Forks, item.MaxRunsPerDay))]
                : [],
        };
    }
}

public sealed record ProfileAgent(string Profile, AgentChoice Agent);

/// <param name="Id">The repository.</param>
/// <param name="Branch">Its branch.</param>
/// <param name="Profiles">What is looked for.</param>
/// <param name="Exclude">Patterns of files that are not read.</param>
/// <param name="Tests">How defects can be shown with a test. Null: code of the repository is never executed.</param>
/// <param name="Repairs">An operator can ask for a repair.</param>
/// <param name="PublishesRepairs">An approved repair becomes a branch.</param>
public sealed record RepositoryPolicy(
    RepositoryId Id, string Branch, IReadOnlyList<string> Profiles, IReadOnlyList<string> Exclude, string? Tests, bool Repairs, bool PublishesRepairs);

/// <param name="Id">Id in the settings.</param>
/// <param name="Enabled">Messages are sent.</param>
/// <param name="Events">What it is told.</param>
/// <param name="Repositories">Empty: the whole workspace.</param>
public sealed record NotificationPolicy(string Id, bool Enabled, IReadOnlyList<NotificationEvent> Events, IReadOnlyList<RepositoryId> Repositories);

/// <param name="Id">Id in the settings.</param>
/// <param name="Kind">The git server.</param>
/// <param name="Enabled">Its events are accepted.</param>
/// <param name="Repository">The only repository it can start an audit of.</param>
/// <param name="Events">Accepted events.</param>
/// <param name="Forks">Also changes from copies of the project.</param>
/// <param name="MaxRunsPerDay">More are refused.</param>
public sealed record WebhookPolicy(string Id, WebhookKind Kind, bool Enabled, RepositoryId Repository, IReadOnlyList<WebhookEvent> Events, bool Forks, int MaxRunsPerDay);
