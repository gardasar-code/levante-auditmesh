using System.Text.Json;
using Levante.AuditMesh.Application;
using Levante.AuditMesh.Application.Agents;
using Levante.AuditMesh.Application.Settings;

namespace Levante.AuditMesh.Evaluation;

/// <summary>What is compared. Every configuration gets the same limits, otherwise the numbers would compare budgets and not agents.</summary>
public sealed record EvaluationPlan
{
    public const int CurrentVersion = 1;

    /// <summary>With fewer repetitions nothing can be said about the spread, and the targets stay unverified.</summary>
    public const int RepetitionsForTargets = 3;

    public const string Fake = "fake";

    public required int SchemaVersion { get; init; }

    public int Repetitions { get; init; } = RepetitionsForTargets;

    /// <summary>Limits of one audit.</summary>
    public LimitSettings Limits { get; init; } = new();

    /// <summary>Upper limit of all audits with real agents together. An audit that could exceed it is not started.</summary>
    public long MaxTotalTokens { get; init; }

    /// <summary>How long one audit may take, also when it waits for a quota.</summary>
    public int MaxMinutes { get; init; } = 60;

    /// <summary>Questions at the same time. More than one helps a server that answers several together.</summary>
    public int Parallel { get; init; } = 1;

    /// <summary>What a model server reads and writes in one call, as <see cref="ProviderLimits.ContextTokens"/>. Needed for a provider that can cut a question.</summary>
    public int? ContextTokens { get; init; }

    /// <summary>Real agents work only in the sandbox of an executor.</summary>
    public ExecutorAddress? Executor { get; init; }

    public required IReadOnlyList<Configuration> Configurations { get; init; }

    /// <summary>Costs nothing and sends nothing.</summary>
    public static EvaluationPlan Default { get; } = new()
    {
        SchemaVersion = CurrentVersion,
        Configurations = [new Configuration { Name = Fake, Discovery = new AgentChoice { Provider = Fake } }],
    };

    public IReadOnlyList<string> RealProviders =>
        [.. Configurations.SelectMany(static item => item.Providers).Where(static provider => provider != Fake).Distinct().Order(StringComparer.Ordinal)];

    public AgentOptions Agents(IReadOnlyCollection<string> allowed) => new()
    {
        Enabled = [.. RealProviders.Where(allowed.Contains)],
        Limits = RealProviders.ToDictionary(static name => name, _ => new ProviderLimits { ContextTokens = ContextTokens, MaxConcurrent = Math.Max(1, Parallel) }),
    };

    public static EvaluationPlan Read(string json) => JsonSerializer.Deserialize<EvaluationPlan>(json, AuditMeshJson.Options)
        ?? throw new JsonException("The plan is empty.");

    /// <param name="allowed">Real agents the person named in the command. The file alone is not a consent.</param>
    /// <returns>Why nothing may start. Empty: it may.</returns>
    public IEnumerable<string> Validate(IReadOnlyCollection<string> allowed)
    {
        if (SchemaVersion != CurrentVersion)
        {
            yield return $"schemaVersion has to be {CurrentVersion}.";
        }

        if (Repetitions is < 1 or > 50)
        {
            yield return "repetitions is from 1 to 50.";
        }

        if (MaxMinutes is < 1 or > 1440)
        {
            yield return "maxMinutes is from 1 to 1440.";
        }

        if (Parallel is < 1 or > 16)
        {
            yield return "parallel is from 1 to 16.";
        }

        if (Limits is not { MaxUnits: >= 1, MaxCalls: >= 1, MaxTokens: >= 1 })
        {
            yield return "Every limit is at least 1.";
        }

        if (Configurations.Count == 0 || Configurations.Select(static item => item.Name).Distinct(StringComparer.Ordinal).Count() != Configurations.Count)
        {
            yield return "At least one configuration is needed, and their names have to differ.";
        }

        foreach (var provider in RealProviders)
        {
            if (!allowed.Contains(provider))
            {
                yield return $"'{provider}' calls a paid model and sends the synthetic repositories to its vendor. Repeat the command with --allow {provider}.";
            }
        }

        if (RealProviders.Count == 0)
        {
            yield break;
        }

        foreach (var problem in Agents(allowed).Validate())
        {
            yield return problem;
        }

        if (Configurations.SelectMany(static item => (AgentChoice[])[item.Discovery, item.Verification ?? item.Discovery])
            .Any(static choice => choice.Model is null && ProviderCatalog.Find(choice.Provider)?.Has(ProviderGap.ModelRequired) == true))
        {
            yield return "A model server has no default model. Name one.";
        }

        if (Executor is null)
        {
            yield return "Real agents need an executor.";
        }

        if (MaxTotalTokens < Limits.MaxTokens)
        {
            yield return "maxTotalTokens has to cover at least one audit (limits.maxTokens).";
        }
    }
}

/// <param name="Url">Address of the executor.</param>
/// <param name="TokenFile">File with the token of the Host.</param>
public sealed record ExecutorAddress(Uri Url, string TokenFile);

public sealed record Configuration
{
    public required string Name { get; init; }

    public required AgentChoice Discovery { get; init; }

    /// <summary>Null: the agent of the discovery checks as well, in a new session.</summary>
    public AgentChoice? Verification { get; init; }

    public IEnumerable<string> Providers => [Discovery.Provider, (Verification ?? Discovery).Provider];

    /// <summary>Only then its numbers say something about models.</summary>
    public bool UsesModels => Providers.All(static provider => provider != EvaluationPlan.Fake);
}
