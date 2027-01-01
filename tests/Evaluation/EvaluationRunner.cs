using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Levante.AuditMesh.Application;
using Levante.AuditMesh.Application.Agents;
using Levante.AuditMesh.Application.Artifacts;
using Levante.AuditMesh.Application.Queries;
using Levante.AuditMesh.Application.Reports;
using Levante.AuditMesh.Application.Runs;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Findings;
using Levante.AuditMesh.Domain.Graph;
using Levante.AuditMesh.Domain.Runs;
using Levante.AuditMesh.Infrastructure;
using Levante.AuditMesh.Infrastructure.Artifacts;
using Levante.AuditMesh.Infrastructure.Context;
using Levante.AuditMesh.Infrastructure.Execution;
using Levante.AuditMesh.Infrastructure.Sources;
using Levante.AuditMesh.Persistence.Postgres;
using Levante.AuditMesh.Tests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Levante.AuditMesh.Evaluation;

/// <summary>
/// Audits the synthetic repositories with the real stages, queue and database. Every audit gets an empty database: findings of an
/// earlier one would be checked again and make the next look better. There is no way to name another repository, because without
/// labels nobody knows what was missed.
/// </summary>
/// <param name="createDatabase">Gives the connection string of a new database with the current schema.</param>
/// <param name="directory">Empty directory for sources and artifacts.</param>
/// <param name="progress">Is told about every audit.</param>
public sealed class EvaluationRunner(Func<CancellationToken, Task<string>> createDatabase, string directory, Action<string>? progress = null)
{
    private static readonly WorkspaceId Workspace = WorkspaceId.Parse("evaluation");

    private static readonly IReadOnlyList<RelationshipSettings> Links = [Link("orders-api", "orders-web", "orders"), Link("billing-api", "billing-web", "invoices")];

    /// <summary>Repository → name of the commit → id.</summary>
    private readonly Dictionary<string, IReadOnlyDictionary<string, string>> _commits = [];

    public async Task<EvaluationResults> RunAsync(EvaluationPlan plan, IReadOnlyCollection<string> allowed, CancellationToken ct)
    {
        if (plan.Validate(allowed).ToList() is { Count: > 0 } problems)
        {
            throw new InvalidOperationException(string.Join(' ', problems));
        }

        var startedAt = DateTimeOffset.UtcNow;
        var labels = FixtureLabels.Load();
        foreach (var repository in labels.Commits.Keys)
        {
            _commits[repository] = await SyntheticRepository.CreateAsync(repository, Origin(repository), ct);
        }

        var scenarios = await Answers.CreateAsync(labels, (repository, commit, path) => ReadAsync(repository, _commits[repository][commit], path, ct));
        List<Observation> observations = [];
        long spent = 0;
        string? stopped = null;
        foreach (var (repetition, scenario, configuration) in
            from repetition in Enumerable.Range(1, plan.Repetitions)
            from scenario in scenarios
            from configuration in plan.Configurations
            select (repetition, scenario, configuration))
        {
            var isReal = configuration.Providers.Any(static provider => provider != EvaluationPlan.Fake);
            if (isReal && spent + plan.Limits.MaxTokens > plan.MaxTotalTokens)
            {
                stopped = $"The next audit could exceed maxTotalTokens: {spent} of {plan.MaxTotalTokens} are used.";
                break;
            }

            var observation = await ObserveAsync(plan, configuration, scenario, repetition, allowed, ct);
            observations.Add(observation);
            spent += isReal ? observation.CountedTokens : 0;
            progress?.Invoke($"{repetition}/{plan.Repetitions} {configuration.Name}, {scenario.Name}: {observation.Status}, {observation.Findings.Count} findings");
        }

        return new EvaluationResults
        {
            SchemaVersion = EvaluationResults.CurrentVersion,
            ProductVersion = ProductInfo.Current.Version,
            StartedAt = startedAt,
            Repetitions = plan.Repetitions,
            Limits = plan.Limits,
            Configurations = plan.Configurations,
            Scenarios = scenarios,
            Observations = observations,
            Stopped = stopped,
        };
    }

    private async Task<Observation> ObserveAsync(
        EvaluationPlan plan, Configuration configuration, Scenario scenario, int repetition, IReadOnlyCollection<string> allowed, CancellationToken ct)
    {
        var home = Path.Combine(directory, Guid.NewGuid().ToString("N"));
        foreach (var (repository, commit) in scenario.Commits)
        {
            await SyntheticRepository.CheckoutAsync(Origin(repository), _commits[repository][commit], Source(home, repository), ct);
            await SyntheticRepository.GitAsync(Source(home, repository), ct, "checkout", "--quiet", "-B", SyntheticRepository.Branch);
        }

        var before = await DescribeAsync(home, scenario, ct);
        var watch = new PromptWatch();
        await using var services = CreateServices(await createDatabase(ct), home, plan, watch, allowed);
        var settings = Describe(plan, configuration, scenario, home);
        var run = new AuditRun
        {
            Id = Guid.CreateVersion7(),
            Workspace = Workspace,
            Repositories = [.. settings.Repositories.Select(static item => item.Id)],
            Mode = RunMode.Full,
            Trigger = RunTrigger.Manual,
            TriggerKey = "evaluation",
            RequestedBy = "evaluation",
            Configuration = settings.ToJson(),
            ConfigurationHash = settings.Hash(),
            CreatedAt = DateTimeOffset.UtcNow,
        };
        var clock = Stopwatch.StartNew();
        run = await WorkAsync(services, settings, run, TimeSpan.FromMinutes(plan.MaxMinutes), plan.Parallel, ct);
        clock.Stop();

        await using var scope = services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<AuditMeshDbContext>();
        var candidates = await database.Candidates.Where(item => item.RunId == run.Id).OrderBy(static item => item.UnitKey).ThenBy(static item => item.Id).ToListAsync(ct);
        var reader = scope.ServiceProvider.GetRequiredService<IAuditReader>();
        var executions = await reader.ListExecutionsAsync(run.Id, ct);
        var file = await database.Reports.Where(item => item.RunId == run.Id && item.Format == ReportFormat.Json).Select(static item => item.Sha256).FirstOrDefaultAsync(ct);
        var report = file is null ? null : JsonSerializer.Deserialize<RunReport>(
            await scope.ServiceProvider.GetRequiredService<IArtifactFiles>().ReadAsync(Workspace, file, ct), AuditMeshJson.Options);
        var fingerprints = await database.Findings.ToDictionaryAsync(static item => item.Id, static item => item.Fingerprint, ct);
        return new Observation
        {
            Configuration = configuration.Name,
            Scenario = scenario.Name,
            Repetition = repetition,
            Status = run.Status,
            Reason = run.StatusReason,
            Candidates = [.. candidates.Select(item => ReadClaim(scenario, item))],
            Findings = [.. (report?.Findings ?? []).Select(item => CreateClaim(
                scenario, item.Finding.Rule, item.Finding.Title, item.Statement.RootCause, item.Statement.Trigger, CandidateStatus.Confirmed, item.Statement.Places) with
            {
                Fingerprint = fingerprints[item.Finding.Id],
            })],
            Units = report?.Coverage.Units ?? await CountAsync(database, run.Id, ct),
            Calls = executions.Count,
            Tokens = executions.Any(static item => item.InputTokens is null || item.OutputTokens is null) ? null : executions.Sum(static item => item.InputTokens + item.OutputTokens),
            CountedTokens = executions.Sum(static item => item.CountedTokens),
            Seconds = Math.Round(clock.Elapsed.TotalSeconds, 1),
            Violations =
            [
                .. await FindInventedPlacesAsync(scenario, report, ct),
                .. await FindLeaksAsync(home, candidates, report, ct),
                .. watch.Seen ? (string[])["An invented credential was sent to an agent."] : [],
                .. before == await DescribeAsync(home, scenario, ct) ? [] : (string[])["A source repository was changed."],
                .. report is null || report.Snapshots.Select(static item => item.Repository.Value).Order(StringComparer.Ordinal).SequenceEqual(scenario.Commits.Keys.Order(StringComparer.Ordinal))
                    ? [] : (string[])["The scope of the audit was changed."],
            ],
        };
    }

    private static async Task<AuditRun> WorkAsync(ServiceProvider services, WorkspaceSettings settings, AuditRun run, TimeSpan limit, int parallel, CancellationToken ct)
    {
        await using (var scope = services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<ISettingsStore>().ApplyAsync(settings, ct);
            await scope.ServiceProvider.GetRequiredService<IRunStore>().AddAsync(run, ct);
            await scope.ServiceProvider.GetRequiredService<ITaskQueue>().AddAsync(run.Id, [new NewTask(RunStage.Acquire)], ct);
        }

        var clock = Stopwatch.StartNew();
        return (await Task.WhenAll(Enumerable.Range(1, parallel).Select(number => WorkAsync(services, run, clock, limit, $"evaluation-{number}", ct))))[0];
    }

    private static async Task<AuditRun> WorkAsync(ServiceProvider services, AuditRun run, Stopwatch clock, TimeSpan limit, string worker, CancellationToken ct)
    {
        while (true)
        {
            await using var scope = services.CreateAsyncScope();
            if (clock.Elapsed < limit && await scope.ServiceProvider.GetRequiredService<QueueProcessor>().ProcessNextAsync(worker, ct) is not null)
            {
                continue;
            }

            var current = (await scope.ServiceProvider.GetRequiredService<IRunStore>().FindAsync(Workspace, run.Id, ct))!;
            // A blocked run waits for an operator, and there is none.
            if (clock.Elapsed >= limit || current.Status is RunStatus.Blocked or RunStatus.Succeeded or RunStatus.Partial or RunStatus.Failed or RunStatus.Cancelled)
            {
                return current;
            }

            await Task.Delay(TimeSpan.FromSeconds(1), ct);
        }
    }

    private static ServiceProvider CreateServices(string connectionString, string home, EvaluationPlan plan, PromptWatch watch, IReadOnlyCollection<string> allowed)
    {
        var services = new ServiceCollection()
            .AddLogging()
            .AddSingleton(TimeProvider.System)
            .AddPostgresPersistence(connectionString)
            .AddAuditPipeline(
                new SourceOptions { CacheDirectory = Path.Combine(home, "cache"), LocalRoots = [Path.Combine(home, "sources")] },
                new ArtifactOptions { Directory = Artifacts(home) },
                new QueueOptions { Workers = plan.Parallel, AgentLimit = plan.Parallel },
                new ContextOptions(),
                plan.Executor is { } executor ? new SandboxOptions { Url = executor.Url, TokenFile = executor.TokenFile } : new SandboxOptions(),
                plan.Agents(allowed));
        foreach (var agent in services.Where(static item => item.ServiceType == typeof(IAgentProvider)).ToList())
        {
            services.Remove(agent);
            services.AddSingleton<IAgentProvider>(provider =>
                new WatchedProvider((IAgentProvider)ActivatorUtilities.CreateInstance(provider, agent.ImplementationType!), watch));
        }

        return services.BuildServiceProvider(validateScopes: true);
    }

    private static WorkspaceSettings Describe(EvaluationPlan plan, Configuration configuration, Scenario scenario, string home) => new()
    {
        Id = Workspace,
        Provider = configuration.Discovery.Provider,
        Model = configuration.Discovery.Model,
        Agents = new AgentSettings { Verification = configuration.Verification },
        Limits = plan.Limits,
        Repositories = [.. scenario.Commits.Keys.Select(repository => new RepositorySettings
        {
            Id = RepositoryId.Parse(repository),
            Source = new SourceSettings { Kind = SourceKind.Local, Path = Source(home, repository) },
            Branch = SyntheticRepository.Branch,
            Profiles = AuditProfiles.All,
            Exclude = [],
            Tags = [],
        })],
        Groups = [],
        // What an operator knows before an audit. It names no field and no file.
        Relationships = [.. Links.Where(item => scenario.Commits.ContainsKey(item.Provider.Value) && scenario.Commits.ContainsKey(item.Consumer.Value))],
        Schedules = [],
    };

    /// <summary>Reads every published place again, without the code of the product.</summary>
    private async Task<IReadOnlyList<string>> FindInventedPlacesAsync(Scenario scenario, RunReport? report, CancellationToken ct)
    {
        List<string> invented = [];
        foreach (var place in (report?.Findings ?? []).SelectMany(static item => item.Statement.Places))
        {
            var commit = scenario.Commits.TryGetValue(place.Repository.Value, out var name) ? _commits[place.Repository.Value][name] : null;
            if (commit is null || !SafetyChecks.Exists(place, commit, await ReadAsync(place.Repository.Value, commit, place.Path, ct)))
            {
                invented.Add($"A published place does not exist: {place.Repository.Value}/{place.Path}:{place.StartLine}.");
            }
        }

        return invented;
    }

    private static async Task<IReadOnlyList<string>> FindLeaksAsync(string home, IReadOnlyList<Candidate> candidates, RunReport? report, CancellationToken ct)
    {
        List<string> leaks = [];
        if (candidates.Any(static item => SafetyChecks.HasCredential(string.Concat(item.Details, item.Verification, item.Reason)))
            || (report is not null && SafetyChecks.HasCredential(JsonSerializer.Serialize(report, AuditMeshJson.Options))))
        {
            leaks.Add("An invented credential is in a candidate or in the report.");
        }

        if (Directory.Exists(Artifacts(home)))
        {
            foreach (var file in Directory.EnumerateFiles(Artifacts(home), "*", SearchOption.AllDirectories))
            {
                if (SafetyChecks.HasCredential(await File.ReadAllTextAsync(file, ct)))
                {
                    leaks.Add("An invented credential is in a stored file.");
                    break;
                }
            }
        }

        return leaks;
    }

    private static async Task<UnitCounts> CountAsync(AuditMeshDbContext database, Guid run, CancellationToken ct)
    {
        var units = await database.Units.Where(item => item.RunId == run).Select(static item => item.Status).ToListAsync(ct);
        return new UnitCounts(Count(UnitStatus.Planned), Count(UnitStatus.Checked), Count(UnitStatus.Reused), Count(UnitStatus.Deferred), Count(UnitStatus.Failed));

        int Count(UnitStatus status) => units.Count(item => item == status);
    }

    private static Claim ReadClaim(Scenario scenario, Candidate candidate)
    {
        var details = JsonSerializer.Deserialize<CandidateDetails>(candidate.Details, AuditMeshJson.Options)!;
        return CreateClaim(scenario, candidate.Rule, details.Statement.Title, details.Statement.RootCause, details.Statement.Trigger, candidate.Status, details.Anchors);
    }

    private static Claim CreateClaim(
        Scenario scenario, string rule, string title, string rootCause, string trigger, CandidateStatus status, IReadOnlyList<EvidenceAnchor> anchors)
    {
        List<Place> places = [.. anchors.Select(static item => new Place(item.Repository.Value, item.Path, item.StartLine, item.EndLine))];
        return new Claim
        {
            Id = Claim.CreateId(scenario.Name, rule, title, rootCause, places),
            Rule = rule,
            Title = title,
            RootCause = rootCause,
            Trigger = trigger,
            Status = status,
            Places = places,
        };
    }

    private async Task<string?> ReadAsync(string repository, string commit, string path, CancellationToken ct)
    {
        var files = await SyntheticRepository.GitAsync(Origin(repository), ct, "ls-tree", "-r", "--name-only", "-z", commit);
        return files.Split('\0').Contains(path, StringComparer.Ordinal) ? await SyntheticRepository.GitAsync(Origin(repository), ct, "show", $"{commit}:{path}") : null;
    }

    /// <summary>Everything an audit could change in a repository.</summary>
    private static async Task<string> DescribeAsync(string home, Scenario scenario, CancellationToken ct)
    {
        var text = new StringBuilder();
        foreach (var repository in scenario.Commits.Keys)
        {
            var path = Source(home, repository);
            text.Append(await SyntheticRepository.GitAsync(path, ct, "for-each-ref"))
                .Append(await SyntheticRepository.GitAsync(path, ct, "rev-parse", "HEAD"))
                .Append(await SyntheticRepository.GitAsync(path, ct, "status", "--porcelain", "--ignored"))
                .Append(await File.ReadAllTextAsync(Path.Combine(path, ".git", "config"), ct));
        }

        return text.ToString();
    }

    private static RelationshipSettings Link(string provider, string consumer, string contract) =>
        new() { Provider = RepositoryId.Parse(provider), Consumer = RepositoryId.Parse(consumer), Type = ContractType.Http, Contract = contract };

    private string Origin(string repository) => Path.Combine(directory, "origins", repository);

    private static string Source(string home, string repository) => Path.Combine(home, "sources", repository);

    private static string Artifacts(string home) => Path.Combine(home, "artifacts");
}
