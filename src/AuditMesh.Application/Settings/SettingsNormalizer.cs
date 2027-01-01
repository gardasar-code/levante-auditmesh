using Levante.AuditMesh.Application.Agents;
using Levante.AuditMesh.Application.Context;
using Levante.AuditMesh.Application.Reports;
using Levante.AuditMesh.Domain;

namespace Levante.AuditMesh.Application.Settings;

/// <summary>Fills in the defaults and checks everything one key alone cannot show.</summary>
public sealed class SettingsNormalizer(IScheduleRules schedules)
{
    private const string DefaultBranch = "main";
    private const int MaxCapabilities = 10;

    private static readonly string[] DefaultExclude =
        ["**/bin/**", "**/obj/**", "**/node_modules/**", "**/dist/**", "**/.next/**"];

    public SettingsResult Normalize(SettingsFile file)
    {
        var problems = new List<SettingsProblem>();
        if (file.SchemaVersion != SettingsFile.SupportedVersion)
        {
            return new SettingsResult([], [new("schemaVersion", $"Only version {SettingsFile.SupportedVersion} is supported.")]);
        }

        if (file.Workspaces.Count == 0)
        {
            problems.Add(new("workspaces", "At least one workspace is required."));
        }

        Unique(file.Workspaces.Select(static item => item.Id.Value), "workspaces", problems);
        var workspaces = file.Workspaces.Select((section, index) => Workspace(section, file.Defaults, $"workspaces[{index}]", problems)).ToList();
        Credentials(file, problems);
        return problems.Count == 0 ? new SettingsResult(workspaces, []) : new SettingsResult([], problems);
    }

    /// <summary>A server must not see the credential of another one, whoever uses it.</summary>
    private static void Credentials(SettingsFile file, List<SettingsProblem> problems)
    {
        var servers = file.Workspaces.SelectMany(static (section, index) => section.ContextServers.Select(server => (Server: server, Path: $"workspaces[{index}].contextServers")))
            .Where(static item => item.Server.CredentialsRef is not null);
        foreach (var group in servers.GroupBy(static item => item.Server.CredentialsRef)
            .Where(static group => group.Select(static item => item.Server.Url.TrimEnd('/')).Distinct(StringComparer.OrdinalIgnoreCase).Skip(1).Any()))
        {
            problems.Add(new(group.First().Path, $"The credential '{group.Key!.Value.Name}' is used for several servers. Every server needs its own."));
        }
    }

    private WorkspaceSettings Workspace(WorkspaceSection section, DefaultsSection file, string path, List<SettingsProblem> problems)
    {
        var defaults = section.Defaults;
        var provider = section.Provider ?? defaults.Provider ?? file.Provider ?? ProviderCatalog.Fake;
        Agent(new AgentChoice { Provider = provider, Model = section.Model }, path, problems);
        foreach (var (choice, place) in ((AgentChoice?, string)[])
        [
            (section.Agents.Verification, "verification"), .. section.Agents.Profiles.Select(static item => ((AgentChoice?)item.Value, $"profiles.{item.Key}")),
            .. section.Agents.Alternatives.Select(static (item, index) => ((AgentChoice?)item, $"alternatives[{index}]")),
        ])
        {
            if (choice is not null)
            {
                Agent(choice, $"{path}.agents.{place}", problems);
            }
        }

        if (section.Agents.Profiles.Keys.Except(AuditProfiles.All).Any())
        {
            problems.Add(new($"{path}.agents.profiles", $"Use one or more of: {string.Join(", ", AuditProfiles.All)}."));
        }

        foreach (var (name, value, max) in ((string, int, int)[])
        [
            ("maxUnits", section.Limits.MaxUnits, 1_000), ("maxFileBytes", section.Limits.MaxFileBytes, 4 * 1024 * 1024),
            ("maxUnitBytes", section.Limits.MaxUnitBytes, 8 * 1024 * 1024), ("maxFiles", section.Limits.MaxFiles, 200_000),
            ("maxCalls", section.Limits.MaxCalls, 10_000), ("maxTokens", section.Limits.MaxTokens, 1_000_000_000),
        ])
        {
            if (value < 1 || value > max)
            {
                problems.Add(new($"{path}.limits.{name}", $"Must be from 1 to {max}."));
            }
        }

        if (section.Repositories.Count == 0)
        {
            problems.Add(new($"{path}.repositories", "At least one repository is required."));
        }

        var known = section.Repositories.Select(static item => item.Id).ToHashSet();
        Unique(section.Repositories.Select(static item => item.Id.Value), $"{path}.repositories", problems);
        var repositories = section.Repositories
            .Select((item, index) => Repository(item, defaults, file, $"{path}.repositories[{index}]", problems)).ToList();
        foreach (var same in repositories.GroupBy(static item => (item.Source.Path ?? item.Source.Url)?.TrimEnd('/')).Where(static same => same.Count() > 1))
        {
            problems.Add(new($"{path}.repositories", $"The same source is used twice: {string.Join(", ", same.Select(static item => item.Id))}."));
        }

        Unique(section.Groups.Select(static item => item.Id), $"{path}.groups", problems);
        foreach (var (group, index) in section.Groups.Select(static (item, index) => (item, index)))
        {
            var place = $"{path}.groups[{index}]";
            Identifier(group.Id, place, problems);
            Known(group.Members, known, $"{place}.members", problems);
            if (group.Members.Count == 0)
            {
                problems.Add(new($"{place}.members", "At least one repository is required."));
            }

            if (group.MaxGraphDepth is < 1 or > 5)
            {
                problems.Add(new($"{place}.maxGraphDepth", "Must be from 1 to 5."));
            }
        }

        foreach (var (link, index) in section.Relationships.Select(static (item, index) => (item, index)))
        {
            var place = $"{path}.relationships[{index}]";
            Known([link.Provider, link.Consumer], known, place, problems);
            if (link.Provider == link.Consumer)
            {
                problems.Add(new(place, "The provider and the consumer must be different."));
            }

            if (link.Contract.Length is 0 or > 200)
            {
                problems.Add(new($"{place}.contract", "Must have 1 to 200 characters."));
            }
        }

        if (section.Relationships.Distinct().Count() != section.Relationships.Count)
        {
            problems.Add(new($"{path}.relationships", "The same relationship is listed twice."));
        }

        Unique(section.Schedules.Select(static item => item.Id), $"{path}.schedules", problems);
        Unique(section.ContextServers.Select(static item => item.Id), $"{path}.contextServers", problems);
        foreach (var (server, index) in section.ContextServers.Select(static (item, index) => (item, index)))
        {
            Context(server, known, $"{path}.contextServers[{index}]", problems);
        }

        Unique(section.AlertSources.Select(static item => item.Id), $"{path}.alertSources", problems);
        foreach (var (source, index) in section.AlertSources.Select(static (item, index) => (item, index)))
        {
            Alerts(source, known, $"{path}.alertSources[{index}]", problems);
        }

        Unique(section.PublishTargets.Select(static item => item.Id), $"{path}.publishTargets", problems);
        foreach (var (target, index) in section.PublishTargets.Select(static (item, index) => (item, index)))
        {
            Publish(target, known, $"{path}.publishTargets[{index}]", problems);
        }

        Unique(section.Webhooks.Select(static item => item.Id), $"{path}.webhooks", problems);
        foreach (var (webhook, index) in section.Webhooks.Select(static (item, index) => (item, index)))
        {
            Webhook(webhook, section.Limits, known, $"{path}.webhooks[{index}]", problems);
        }

        Unique(section.Notifications.Select(static item => item.Id), $"{path}.notifications", problems);
        foreach (var (target, index) in section.Notifications.Select(static (item, index) => (item, index)))
        {
            Notification(target, known, $"{path}.notifications[{index}]", problems);
        }

        return new WorkspaceSettings
        {
            Id = section.Id,
            Provider = provider,
            Model = section.Model,
            Agents = section.Agents,
            Limits = section.Limits,
            Repositories = repositories,
            Groups = section.Groups,
            Relationships = section.Relationships,
            Schedules = [.. section.Schedules.Select((item, index) =>
                Schedule(item, section, defaults.TimeZone ?? file.TimeZone ?? "UTC", known, $"{path}.schedules[{index}]", problems))],
            ContextServers = section.ContextServers,
            AlertSources = section.AlertSources,
            PublishTargets = section.PublishTargets,
            Webhooks = section.Webhooks,
            Notifications = section.Notifications,
        };
    }

    private static void Agent(AgentChoice choice, string path, List<SettingsProblem> problems)
    {
        if (ProviderCatalog.Find(choice.Provider) is not { } traits)
        {
            problems.Add(new($"{path}.provider", $"Available providers: {string.Join(", ", ProviderCatalog.Ids)}."));
        }
        else if (choice.Model is null && traits.Has(ProviderGap.ModelRequired))
        {
            problems.Add(new($"{path}.model", $"The provider '{choice.Provider}' has no default model. Name one."));
        }

        if (choice.Model is { } model && (model.Length is 0 or > 100 || model[0] == '-' || !model.All(static symbol => char.IsAsciiLetterOrDigit(symbol) || symbol is '-' or '.' or '_' or ':' or '/')))
        {
            problems.Add(new($"{path}.model", "Not a valid name of a model."));
        }
    }

    private static void Context(ContextServerSettings server, HashSet<RepositoryId> known, string path, List<SettingsProblem> problems)
    {
        Identifier(server.Id, path, problems);
        if (!Uri.TryCreate(server.Url, UriKind.Absolute, out var url) || url.Scheme is not ("https" or "http"))
        {
            problems.Add(new($"{path}.url", "An https:// URL is needed, or http:// inside the own network."));
        }
        else if (url.UserInfo.Length > 0 || url.Query.Length > 0 || url.Fragment.Length > 0)
        {
            problems.Add(new($"{path}.url", "The URL must not contain credentials or parameters. Use credentialsRef."));
        }

        foreach (var (name, value, max) in ((string, int, int)[])
            [("maxCallsPerRun", server.MaxCallsPerRun, 200), ("maxResultBytes", server.MaxResultBytes, 512 * 1024), ("timeoutSeconds", server.TimeoutSeconds, 120)])
        {
            if (value < 1 || value > max)
            {
                problems.Add(new($"{path}.{name}", $"Must be from 1 to {max}."));
            }
        }

        Known(server.Repositories, known, $"{path}.repositories", problems);
        foreach (var (name, value) in ((string, string?)[])[("version", server.Version), ("license", server.License)])
        {
            if (value is not null && (value.Length is 0 or > 100 || PlainText.Clean(value) != value))
            {
                problems.Add(new($"{path}.{name}", "Must have 1 to 100 visible characters."));
            }
        }

        // Schemas were possible before these fields existed.
        if (server is { Enabled: true, Kind: not ContextKind.Schemas } && (server.Version is null || server.License is null || server.ApprovedUntil is null || server.Repositories.Count == 0))
        {
            problems.Add(new(path, "A source of this kind needs version, license, approvedUntil and repositories before it can be enabled."));
        }

        // All of them can end up in one question to an agent.
        if (server.Kind != ContextKind.Schemas && server.Capabilities.Count > MaxCapabilities)
        {
            problems.Add(new($"{path}.capabilities", $"Up to {MaxCapabilities} capabilities can be approved for a source of this kind."));
        }

        if (server is { Enabled: true, Capabilities.Count: 0 })
        {
            problems.Add(new($"{path}.capabilities", "An enabled server needs at least one approved capability. The command discover lists them."));
        }

        foreach (var (item, index) in server.Capabilities.Select(static (item, index) => (item, index)))
        {
            var place = $"{path}.capabilities[{index}]";
            if (item.Tool is null == item.Resource is null)
            {
                problems.Add(new(place, "Use either tool or resource."));
            }

            if (item.Digest.Length != 64 || !item.Digest.All(char.IsAsciiHexDigitLower))
            {
                problems.Add(new($"{place}.digest", "The digest has 64 hexadecimal digits. The command discover shows it."));
            }

            if (ContextArguments.FindProblem(server.Kind, item) is { } problem)
            {
                problems.Add(new($"{place}.arguments", problem));
            }
        }
    }

    private static void Alerts(AlertSourceSettings source, HashSet<RepositoryId> known, string path, List<SettingsProblem> problems)
    {
        Identifier(source.Id, path, problems);
        Known(source.Repositories, known, $"{path}.repositories", problems);
        if (source.Repositories.Count == 0)
        {
            problems.Add(new($"{path}.repositories", "At least one repository is required."));
        }

        if (source.Tools.Count is 0 or > 20 || source.Tools.Distinct().Count() != source.Tools.Count || source.Tools.Any(static tool => tool.Length > 100 || PlainText.Clean(tool) != tool || tool.Length == 0))
        {
            problems.Add(new($"{path}.tools", "1 to 20 different names of tools are needed, as they are written in the file of the tool."));
        }

        if (source.Tools.Contains(SarifReport.ToolName))
        {
            problems.Add(new($"{path}.tools", "The own results of AuditMesh are not a source."));
        }
    }

    private static void Publish(PublishTargetSettings target, HashSet<RepositoryId> known, string path, List<SettingsProblem> problems)
    {
        Identifier(target.Id, path, problems);
        Known(target.Repositories, known, $"{path}.repositories", problems);
        if (target.Repositories.Count == 0)
        {
            problems.Add(new($"{path}.repositories", "At least one repository is required."));
        }

        if (target.Labels.Count > 10 || target.Labels.Any(static label => label.Length is 0 or > 50 || label.Trim() != label || !label.All(static symbol => char.IsLetterOrDigit(symbol) || symbol is ' ' or '-' or '_' or '.' or ':' or '/')))
        {
            problems.Add(new($"{path}.labels", "Up to 10 labels of 1 to 50 letters, digits, spaces and - _ . : /"));
        }

        Project(target, path, problems);
    }

    private static void Project(IProjectAddress target, string path, List<SettingsProblem> problems)
    {
        if (target.Kind == PublishKind.Fake)
        {
            if (target is not { Project: null, ApiUrl: null, CredentialsRef: null, AllowPublic: false })
            {
                problems.Add(new($"{path}.kind", "The kind fake calls nobody, so it has no project, apiUrl, credentialsRef or allowPublic."));
            }

            return;
        }

        if (target.Project is not { Length: <= 300 } project || project.Split('/') is not { Length: > 1 } parts || (target.Kind == PublishKind.GitHub && parts.Length != 2)
            || Array.Exists(parts, static part => part is "" or "." or ".." || !part.All(static symbol => char.IsAsciiLetterOrDigit(symbol) || symbol is '-' or '_' or '.')))
        {
            problems.Add(new($"{path}.project", "The full name of the project on the server is needed, for example group/orders."));
        }

        if (target.CredentialsRef is null)
        {
            problems.Add(new($"{path}.credentialsRef", "A credential is needed."));
        }

        if (target.ApiUrl is { } url && !NotificationAddress.IsValid(url))
        {
            problems.Add(new($"{path}.apiUrl", "An https:// URL without parameters is needed, or http:// inside the own network."));
        }
    }

    private static void Webhook(WebhookSettings webhook, LimitSettings limits, HashSet<RepositoryId> known, string path, List<SettingsProblem> problems)
    {
        Identifier(webhook.Id, path, problems);
        Known([webhook.Repository], known, $"{path}.repository", problems);
        if (webhook.Project.Length > 300 || webhook.Project.Split('/') is not { Length: > 1 } parts || Array.Exists(parts, static part => part.Length == 0 || part.Any(char.IsWhiteSpace)))
        {
            problems.Add(new($"{path}.project", "The full name of the project on the server is needed, for example group/orders-api."));
        }

        if (webhook.Events.Count == 0)
        {
            problems.Add(new($"{path}.events", "At least one event is required."));
        }

        if (webhook.MaxRunsPerDay is < 1 or > 1000)
        {
            problems.Add(new($"{path}.maxRunsPerDay", "Must be from 1 to 1000."));
        }

        if (webhook.MaxTokens < 1 || webhook.MaxTokens > limits.MaxTokens)
        {
            problems.Add(new($"{path}.maxTokens", $"Must be from 1 to {limits.MaxTokens}, the budget of the workspace."));
        }
    }

    private static void Notification(NotificationSettings target, HashSet<RepositoryId> known, string path, List<SettingsProblem> problems)
    {
        Identifier(target.Id, path, problems);
        Known(target.Repositories, known, $"{path}.repositories", problems);
        if (target.Url is null == target.UrlRef is null)
        {
            problems.Add(new($"{path}.url", "Use either url or urlRef."));
        }
        else if (target.Url is { } text && !NotificationAddress.IsValid(text))
        {
            problems.Add(new($"{path}.url", NotificationAddress.Rule));
        }

        if (target.Events.Count == 0)
        {
            problems.Add(new($"{path}.events", "At least one event is required."));
        }
    }

    private static RepositorySettings Repository(
        RepositorySection section, DefaultsSection workspace, DefaultsSection file, string path, List<SettingsProblem> problems)
    {
        Source(section.Source, $"{path}.source", problems);
        var branch = section.Branch ?? workspace.Branch ?? file.Branch ?? DefaultBranch;
        if (!IsBranch(branch))
        {
            problems.Add(new($"{path}.branch", "Not a valid name of a branch."));
        }

        var profiles = section.Profiles ?? workspace.Profiles ?? file.Profiles ?? AuditProfiles.All;
        if (profiles.Count == 0 || profiles.Except(AuditProfiles.All).Any())
        {
            problems.Add(new($"{path}.profiles", $"Use one or more of: {string.Join(", ", AuditProfiles.All)}."));
        }

        IReadOnlyList<string> exclude =
            [.. DefaultExclude.Concat(file.Exclude ?? []).Concat(workspace.Exclude ?? []).Concat(section.Exclude ?? []).Distinct()];
        if (exclude.Any(static pattern => pattern.Length is 0 or > 200 || pattern.StartsWith('/') || pattern.Contains("..", StringComparison.Ordinal)))
        {
            problems.Add(new($"{path}.exclude", "A pattern is relative to the root of the repository and has no '..'."));
        }

        if (section.Tests is { } tests)
        {
            if (!WorkspaceId.TryParse(tests.Recipe, out _))
            {
                problems.Add(new($"{path}.tests.recipe", "Use lowercase letters, digits and hyphens."));
            }

            if (tests.Directory.Length > 200 || tests.Directory.Split('/').Any(static part => part is "" or "." or ".." || !part.All(static symbol => char.IsAsciiLetterOrDigit(symbol) || symbol is '.' or '_' or '-')))
            {
                problems.Add(new($"{path}.tests.directory", "The directory is relative to the root of the repository and has no '..'."));
            }

            if (string.IsNullOrWhiteSpace(tests.Framework) || tests.Framework.Length > 500)
            {
                problems.Add(new($"{path}.tests.framework", "Must have 1 to 500 characters."));
            }
        }

        if (section.Repair?.Publish is { } publish)
        {
            Project(publish, $"{path}.repair.publish", problems);
        }

        return new RepositorySettings
        {
            Id = section.Id,
            Source = section.Source,
            Branch = branch,
            Profiles = [.. profiles.Distinct()],
            Exclude = exclude,
            Tags = [.. section.Tags.Distinct()],
            Tests = section.Tests,
            Repair = section.Repair,
        };
    }

    private static void Source(SourceSettings source, string path, List<SettingsProblem> problems)
    {
        if (source.Kind == SourceKind.Local)
        {
            if (source.Path is null || !source.Path.StartsWith('/') || source.Path.Split('/').Contains(".."))
            {
                problems.Add(new($"{path}.path", "A local source needs an absolute path without '..'."));
            }

            if (source.Url is not null || source.CredentialsRef is not null)
            {
                problems.Add(new(path, "A local source has only a path."));
            }

            return;
        }

        // The value is not repeated: a URL is a usual place for a forgotten token.
        if (!Uri.TryCreate(source.Url, UriKind.Absolute, out var url) || url.Scheme is not ("https" or "ssh"))
        {
            problems.Add(new($"{path}.url", "A remote source needs an https:// or ssh:// URL."));
        }
        else if (url.UserInfo.Contains(':', StringComparison.Ordinal) || (url.Scheme == "https" && url.UserInfo.Length > 0)
            || url.Query.Length > 0 || url.Fragment.Length > 0)
        {
            problems.Add(new($"{path}.url", "The URL must not contain credentials or parameters. Use credentialsRef."));
        }

        if (source.Path is not null)
        {
            problems.Add(new(path, "A remote source has no path."));
        }
    }

    private ScheduleSettings Schedule(
        ScheduleSettings item, WorkspaceSection workspace, string timeZone, HashSet<RepositoryId> known, string path, List<SettingsProblem> problems)
    {
        Identifier(item.Id, path, problems);
        if (!schedules.IsValidCron(item.Cron))
        {
            problems.Add(new($"{path}.cron", "Not a Quartz expression. It has six or seven fields and starts with seconds: 0 0 4 * * ?"));
        }

        if (item.Group is not null && workspace.Groups.All(group => group.Id != item.Group))
        {
            problems.Add(new($"{path}.group", "There is no group with this id."));
        }

        if (item.Group is not null && item.Repositories.Count > 0)
        {
            problems.Add(new(path, "Use either group or repositories."));
        }

        Known(item.Repositories, known, $"{path}.repositories", problems);
        var zone = item.TimeZone ?? timeZone;
        if (!TimeZoneInfo.TryFindSystemTimeZoneById(zone, out _))
        {
            problems.Add(new($"{path}.timeZone", "Unknown time zone. Use a name like Europe/Madrid."));
        }

        return item with { TimeZone = zone };
    }

    private static bool IsBranch(string name) => name.Length is > 0 and <= 200
        && name.All(static symbol => char.IsAsciiLetterOrDigit(symbol) || symbol is '/' or '-' or '_' or '.' or '#')
        && name[0] is not ('-' or '/' or '.') && !name.EndsWith('/') && !name.EndsWith(".lock", StringComparison.Ordinal)
        && !name.Contains("..", StringComparison.Ordinal) && !name.Contains("//", StringComparison.Ordinal);

    private static void Identifier(string id, string path, List<SettingsProblem> problems)
    {
        if (!WorkspaceId.TryParse(id, out _))
        {
            problems.Add(new($"{path}.id", "Use lowercase letters, digits and hyphens."));
        }
    }

    private static void Known(IEnumerable<RepositoryId> ids, HashSet<RepositoryId> known, string path, List<SettingsProblem> problems)
    {
        foreach (var id in ids.Where(id => !known.Contains(id)).Distinct())
        {
            problems.Add(new(path, $"There is no repository '{id}' in this workspace."));
        }
    }

    private static void Unique(IEnumerable<string> ids, string path, List<SettingsProblem> problems)
    {
        foreach (var same in ids.GroupBy(static id => id).Where(static same => same.Count() > 1))
        {
            problems.Add(new(path, $"The id '{same.Key}' is used {same.Count()} times."));
        }
    }
}
