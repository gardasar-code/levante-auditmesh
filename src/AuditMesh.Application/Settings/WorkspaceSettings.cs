using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Findings;
using Levante.AuditMesh.Domain.Graph;
using Levante.AuditMesh.Domain.Publishing;
using Levante.AuditMesh.Domain.Runs;

namespace Levante.AuditMesh.Application.Settings;

/// <summary>
/// Checked settings of one workspace with all defaults filled in. This form is stored and frozen in every run. It holds names of
/// credentials, never their values, and is itself a valid part of a settings file.
/// </summary>
public sealed record WorkspaceSettings
{
    public required WorkspaceId Id { get; init; }

    public required string Provider { get; init; }

    /// <summary>Null: the provider chooses.</summary>
    public string? Model { get; init; }

    public AgentSettings Agents { get; init; } = new();

    public required LimitSettings Limits { get; init; }

    public required IReadOnlyList<RepositorySettings> Repositories { get; init; }

    public required IReadOnlyList<GroupSettings> Groups { get; init; }

    public required IReadOnlyList<RelationshipSettings> Relationships { get; init; }

    public required IReadOnlyList<ScheduleSettings> Schedules { get; init; }

    public IReadOnlyList<ContextServerSettings> ContextServers { get; init; } = [];

    public IReadOnlyList<AlertSourceSettings> AlertSources { get; init; } = [];

    public IReadOnlyList<PublishTargetSettings> PublishTargets { get; init; } = [];

    public IReadOnlyList<WebhookSettings> Webhooks { get; init; } = [];

    public IReadOnlyList<NotificationSettings> Notifications { get; init; } = [];

    [JsonIgnore]
    public AgentChoice DefaultAgent => new() { Provider = Provider, Model = Model };

    /// <summary>What a run may ask for: only what is written in the settings.</summary>
    [JsonIgnore]
    public IReadOnlyList<AgentChoice> KnownAgents =>
        [.. ((AgentChoice?[])[DefaultAgent, Agents.Verification, .. Agents.Profiles.Values, .. Agents.Alternatives]).OfType<AgentChoice>().Distinct()];

    public AgentChoice AgentFor(string profile) => Agents.Profiles.GetValueOrDefault(profile) ?? DefaultAgent;

    public string ToJson() => JsonSerializer.Serialize(this, AuditMeshJson.Options);

    public string Hash() => Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(this, AuditMeshJson.Options)));

    public static WorkspaceSettings FromJson(string json) =>
        JsonSerializer.Deserialize<WorkspaceSettings>(json, AuditMeshJson.Options)!;

    /// <summary>A settings file with this workspace only.</summary>
    public string Export() => JsonSerializer.Serialize(
        new { schemaVersion = SettingsFile.SupportedVersion, workspaces = (WorkspaceSettings[])[this] }, AuditMeshJson.Options);
}

/// <summary>Upper limits of one run. What does not fit is reported as deferred.</summary>
public sealed record LimitSettings
{
    /// <summary>Analysis units in one run.</summary>
    public int MaxUnits { get; init; } = 40;

    /// <summary>A larger file is not analyzed.</summary>
    public int MaxFileBytes { get; init; } = 256 * 1024;

    /// <summary>Source text of one unit.</summary>
    public int MaxUnitBytes { get; init; } = 400 * 1024;

    public int MaxFiles { get; init; } = 20_000;

    /// <summary>Calls of agents.</summary>
    public int MaxCalls { get; init; } = 300;

    /// <summary>Input and output together. A call without a report counts with an estimate.</summary>
    public int MaxTokens { get; init; } = 3_000_000;
}

/// <summary>A provider and one of its models.</summary>
public sealed record AgentChoice
{
    public required string Provider { get; init; }

    /// <summary>Null: the provider chooses.</summary>
    public string? Model { get; init; }
}

/// <summary>Who does what. Everything that is not named here goes to the provider of the workspace.</summary>
public sealed record AgentSettings
{
    /// <summary>Checks the statements of the others. Another provider makes the check more independent.</summary>
    public AgentChoice? Verification { get; init; }

    /// <summary>By the name of the profile.</summary>
    public IReadOnlyDictionary<string, AgentChoice> Profiles { get; init; } = new Dictionary<string, AgentChoice>();

    /// <summary>What an operator may choose for a single run, in addition to the ones above.</summary>
    public IReadOnlyList<AgentChoice> Alternatives { get; init; } = [];

    /// <summary>Who works in an audit with these settings.</summary>
    public IReadOnlyList<AgentChoice> Used(AgentChoice standard) => [.. ((AgentChoice?[])[standard, Verification, .. Profiles.Values]).OfType<AgentChoice>().Distinct()];
}

public sealed record RepositorySettings
{
    public required RepositoryId Id { get; init; }

    public required SourceSettings Source { get; init; }

    public required string Branch { get; init; }

    public required IReadOnlyList<string> Profiles { get; init; }

    public required IReadOnlyList<string> Exclude { get; init; }

    public required IReadOnlyList<string> Tags { get; init; }

    /// <summary>Null: code of the repository is never executed.</summary>
    public TestSettings? Tests { get; init; }

    /// <summary>Null: nobody writes repairs for the repository.</summary>
    public RepairSettings? Repair { get; init; }
}

/// <summary>Allows an operator to ask an agent for a repair of a finding (ADR-036).</summary>
public sealed record RepairSettings
{
    /// <summary>Null: a repair can only be read and downloaded.</summary>
    public RepairPublishSettings? Publish { get; init; }
}

/// <summary>Where an approved repair becomes a branch with a pull or merge request. Nothing is ever merged.</summary>
public sealed record RepairPublishSettings : IProjectAddress
{
    public required PublishKind Kind { get; init; }

    public string? ApiUrl { get; init; }

    public string? Project { get; init; }

    /// <summary>Token of an account that may write branches and requests, and nothing else.</summary>
    public SecretRef? CredentialsRef { get; init; }

    public bool AllowPublic { get; init; }
}

/// <summary>A project on a git server and the credential for it.</summary>
public interface IProjectAddress
{
    PublishKind Kind { get; }

    /// <summary>Address of the API, for a server of your own. Null: the public one.</summary>
    string? ApiUrl { get; }

    /// <summary>Full name, for example <c>group/orders</c>.</summary>
    string? Project { get; }

    SecretRef? CredentialsRef { get; }

    /// <summary>The project may be one that everybody can read.</summary>
    bool AllowPublic { get; }
}

/// <summary>Allows to show confirmed defects with a test. The recipe is described at the executor.</summary>
public sealed record TestSettings
{
    public required string Recipe { get; init; }

    /// <summary>Where the test is placed, relative to the root of the repository.</summary>
    public required string Directory { get; init; }

    /// <summary>For the agent: language, framework and what is installed in the image.</summary>
    public required string Framework { get; init; }
}

public enum SourceKind
{
    /// <summary>A repository on the disk of the server. It is only read.</summary>
    Local,

    /// <summary>A git server.</summary>
    Remote,
}

public sealed record SourceSettings
{
    public required SourceKind Kind { get; init; }

    public string? Path { get; init; }

    public string? Url { get; init; }

    public SecretRef? CredentialsRef { get; init; }
}

public sealed record GroupSettings
{
    public required string Id { get; init; }

    public required IReadOnlyList<RepositoryId> Members { get; init; }

    public int MaxGraphDepth { get; init; } = 2;
}

/// <summary>A dependency the operator knows about. It limits the scope and does not prove that the contract is used.</summary>
public sealed record RelationshipSettings
{
    public required RepositoryId Provider { get; init; }

    public required RepositoryId Consumer { get; init; }

    public required ContractType Type { get; init; }

    /// <summary>For example the name of a package or a route.</summary>
    public required string Contract { get; init; }
}

public sealed record ScheduleSettings
{
    public required string Id { get; init; }

    /// <summary>Id of a group. Without it the schedule covers <see cref="Repositories"/>, or the whole workspace.</summary>
    public string? Group { get; init; }

    public IReadOnlyList<RepositoryId> Repositories { get; init; } = [];

    public required RunMode Mode { get; init; }

    /// <summary>Quartz format, with seconds.</summary>
    public required string Cron { get; init; }

    public string? TimeZone { get; init; }

    public bool Enabled { get; init; } = true;
}

/// <summary>What a source of context knows. It decides what it can be asked and who gets the answer (ADR-037).</summary>
public enum ContextKind
{
    /// <summary>Schemas and notes about contracts, for the links between repositories.</summary>
    Schemas,

    /// <summary>Decisions and rules of the team.</summary>
    Documentation,

    /// <summary>An index of the code. It gets to know commits and directories.</summary>
    Code,
}

/// <summary>An external MCP server that explains contracts or code. Without an approval by the operator nothing is asked.</summary>
public sealed record ContextServerSettings
{
    public required string Id { get; init; }

    public ContextKind Kind { get; init; }

    public bool Enabled { get; init; }

    public required string Url { get; init; }

    public SecretRef? CredentialsRef { get; init; }

    public int MaxCallsPerRun { get; init; } = 20;

    public int MaxResultBytes { get; init; } = 128 * 1024;

    /// <summary>For the connection and for each call.</summary>
    public int TimeoutSeconds { get; init; } = 30;

    /// <summary>The version somebody has looked at, as the server says it. Another one is not asked. Null: any.</summary>
    public string? Version { get; init; }

    /// <summary>License or terms somebody has read. Only a record.</summary>
    public string? License { get; init; }

    /// <summary>The last day of the approval, in UTC. Null: it has no end.</summary>
    public DateOnly? ApprovedUntil { get; init; }

    /// <summary>Repositories the server can be asked about. Empty: all of the workspace.</summary>
    public IReadOnlyList<RepositoryId> Repositories { get; init; } = [];

    /// <summary>What is approved. Everything else the server offers is ignored.</summary>
    public IReadOnlyList<ContextCapabilitySettings> Capabilities { get; init; } = [];

    /// <param name="repositories">Repositories a question is about.</param>
    public bool Covers(IEnumerable<RepositoryId> repositories) => Repositories.Count == 0 || repositories.All(Repositories.Contains);

    public bool IsExpired(DateTimeOffset now) => ApprovedUntil < DateOnly.FromDateTime(now.UtcDateTime);
}

/// <summary>Either a tool or a resource, approved in one exact version.</summary>
public sealed record ContextCapabilitySettings
{
    public string? Tool { get; init; }

    /// <summary>The template as the server lists it.</summary>
    public string? Resource { get; init; }

    /// <summary>From the command <c>discover</c>. When the server changes the description, the approval ends.</summary>
    public required string Digest { get; init; }

    /// <summary>Texts with placeholders such as <c>{contract}</c>.</summary>
    public IReadOnlyDictionary<string, string> Arguments { get; init; } = new Dictionary<string, string>();

    [JsonIgnore]
    public string Name => Tool ?? Resource!;
}

/// <summary>Somebody who uploads results of static analysis tools (ADR-032). They are hints for the agents and prove nothing.</summary>
public sealed record AlertSourceSettings
{
    public required string Id { get; init; }

    public bool Enabled { get; init; }

    public required IReadOnlyList<RepositoryId> Repositories { get; init; }

    /// <summary>Approved tools, by the name of the driver in the file. Results of others are refused.</summary>
    public required IReadOnlyList<string> Tools { get; init; }
}

public enum PublishKind
{
    /// <summary>Keeps the issues in memory and calls nobody. For trying it out.</summary>
    Fake,
    GitHub,
    GitLab,
}

/// <summary>An issue tracker for findings. Nothing is written there without an approval of the exact texts.</summary>
public sealed record PublishTargetSettings : IProjectAddress
{
    public required string Id { get; init; }

    public required PublishKind Kind { get; init; }

    /// <summary>Without it plans are possible, and none can be approved.</summary>
    public bool Enabled { get; init; }

    /// <summary>Address of the API, for a server of your own. Null: the public one.</summary>
    public string? ApiUrl { get; init; }

    /// <summary>Full name of the project that gets the issues, for example <c>group/orders</c>.</summary>
    public string? Project { get; init; }

    /// <summary>Token of an account that may write issues.</summary>
    public SecretRef? CredentialsRef { get; init; }

    /// <summary>The project may be one that everybody can read.</summary>
    public bool AllowPublic { get; init; }

    /// <summary>A finding is published only when all its repositories are here.</summary>
    public required IReadOnlyList<RepositoryId> Repositories { get; init; }

    /// <summary>What is less severe is not planned unless somebody names it.</summary>
    public Severity MinSeverity { get; init; } = Severity.Medium;

    public IReadOnlyList<string> Labels { get; init; } = [];
}

public enum WebhookKind
{
    GitHub,
    GitLab,
}

public enum WebhookEvent
{
    /// <summary>New commits on the branch of the repository.</summary>
    Push,

    /// <summary>A pull or merge request into this branch.</summary>
    Proposal,
}

/// <summary>Lets a git server report new commits (ADR-030). An event can only start an audit of the repository that is named here.</summary>
public sealed record WebhookSettings
{
    public required string Id { get; init; }

    public required WebhookKind Kind { get; init; }

    public bool Enabled { get; init; }

    /// <summary>The key that signs the events.</summary>
    public required SecretRef SecretRef { get; init; }

    /// <summary>Full name of the project on the server, for example <c>group/orders-api</c>. An event of another one is refused.</summary>
    public required string Project { get; init; }

    public required RepositoryId Repository { get; init; }

    public IReadOnlyList<WebhookEvent> Events { get; init; } = [WebhookEvent.Push, WebhookEvent.Proposal];

    /// <summary>Changes from copies of the project too. Then a stranger can spend the budget.</summary>
    public bool Forks { get; init; }

    public int MaxRunsPerDay { get; init; } = 20;

    /// <summary>A smaller budget for a run than the one of the workspace.</summary>
    public int? MaxTokens { get; init; }
}

/// <summary>Where short messages go. They hold numbers, ids and states, never a text about a defect.</summary>
public sealed record NotificationSettings
{
    public required string Id { get; init; }

    public bool Enabled { get; init; }

    /// <summary>Either this or <see cref="UrlRef"/>.</summary>
    public string? Url { get; init; }

    /// <summary>For services whose address is itself a secret.</summary>
    public SecretRef? UrlRef { get; init; }

    /// <summary>The key that signs the messages. Null: they are not signed.</summary>
    public SecretRef? SecretRef { get; init; }

    public required IReadOnlyList<NotificationEvent> Events { get; init; }

    /// <summary>Only what concerns these repositories and no others. Empty: the whole workspace.</summary>
    public IReadOnlyList<RepositoryId> Repositories { get; init; } = [];
}
