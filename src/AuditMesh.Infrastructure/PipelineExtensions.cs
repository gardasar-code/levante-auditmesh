using Levante.AuditMesh.Application;
using Levante.AuditMesh.Application.Agents;
using Levante.AuditMesh.Application.Alerts;
using Levante.AuditMesh.Application.Artifacts;
using Levante.AuditMesh.Application.Context;
using Levante.AuditMesh.Application.Contracts;
using Levante.AuditMesh.Application.Findings;
using Levante.AuditMesh.Application.Notifications;
using Levante.AuditMesh.Application.Planning;
using Levante.AuditMesh.Application.Publishing;
using Levante.AuditMesh.Application.Repairs;
using Levante.AuditMesh.Application.Reproduction;
using Levante.AuditMesh.Application.Runs;
using Levante.AuditMesh.Application.Semantics;
using Levante.AuditMesh.Application.Sources;
using Levante.AuditMesh.Application.Workers;
using Levante.AuditMesh.Infrastructure.Agents;
using Levante.AuditMesh.Infrastructure.Artifacts;
using Levante.AuditMesh.Infrastructure.Context;
using Levante.AuditMesh.Infrastructure.Contracts;
using Levante.AuditMesh.Infrastructure.Execution;
using Levante.AuditMesh.Infrastructure.Integrations;
using Levante.AuditMesh.Infrastructure.Publishing;
using Levante.AuditMesh.Infrastructure.Semantics;
using Levante.AuditMesh.Infrastructure.Sources;
using Levante.AuditMesh.Infrastructure.Symbols;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Levante.AuditMesh.Infrastructure;

public static class PipelineExtensions
{
    /// <summary>One for every provider of the <see cref="ProviderCatalog"/> that sends something. A test compares both.</summary>
    internal static IReadOnlyDictionary<string, Type> Adapters { get; } = new Dictionary<string, Type>
    {
        [ProviderCatalog.Codex] = typeof(CodexProvider),
        [ProviderCatalog.Claude] = typeof(ClaudeProvider),
        [ProviderCatalog.ModelServer] = typeof(ModelServerProvider),
        [ProviderCatalog.OpenCode] = typeof(OpenCodeProvider),
    };

    /// <summary>The stages of an audit and everything they need except the database.</summary>
    public static IServiceCollection AddAuditPipeline(this IServiceCollection services, SourceOptions sources, ArtifactOptions artifacts, QueueOptions queue, ContextOptions context, SandboxOptions sandbox, AgentOptions agents, SemanticOptions? semantics = null)
    {
        services.AddSingleton(sources);
        services.AddSingleton(artifacts);
        services.AddSingleton(queue);
        services.AddSingleton<ISourceStore, GitSourceStore>();
        services.AddSingleton<ISourceCache, MirrorCache>();
        services.AddSingleton<IArtifactFiles, FileArtifacts>();
        services.AddSingleton<IStorageMark, StorageMark>();
        services.AddSingleton<ISymbolReader, SymbolReader>();
        services.AddSingleton<IYamlDocuments, YamlDocuments>();
        // An installation registers its own before.
        services.TryAddSingleton(new RetentionOptions());
        services.AddScoped<ArtifactService>();
        services.AddScoped<RetentionService>();
        services.AddSingleton(context);
        services.AddSingleton<IContextGateway, McpContextGateway>();
        services.AddScoped<ContextCollector>();
        services.AddSingleton(sandbox);
        services.AddSingleton(agents);
        services.AddSingleton<SandboxClient>();
        services.AddSingleton<IAgentVersions>(static provider => provider.GetRequiredService<SandboxClient>());
        services.AddSingleton<ITestSandbox, SandboxedTests>();
        services.AddSingleton<IAgentProvider, FakeAgentProvider>();
        foreach (var adapter in agents.Enabled.Distinct(StringComparer.Ordinal).Select(Adapters.GetValueOrDefault).OfType<Type>())
        {
            services.AddSingleton(typeof(IAgentProvider), adapter);
        }

        services.AddSingleton(semantics ?? new SemanticOptions());
        services.AddSingleton<ICodeAnalyzer, CSharpAnalyzer>();
        services.AddSingleton<ICodeAnalyzer, TypeScriptAnalyzer>();
        services.AddScoped<CodeIndexer>();
        services.AddScoped<FactsView>();
        services.AddScoped<AlertSelector>();
        services.AddScoped<AlertsView>();
        services.AddScoped<ExchangeKeeper>();
        services.AddScoped<AgentRunner>();
        services.AddScoped<Reproducer>();
        services.AddScoped<IStageHandler, AcquireHandler>();
        services.AddScoped<IStageHandler, PlanHandler>();
        services.AddScoped<IStageHandler, AnalyzeHandler>();
        services.AddScoped<IStageHandler, VerifyHandler>();
        services.AddScoped<IStageHandler, ReconcileHandler>();
        services.AddScoped<IStageHandler, ReportHandler>();
        services.AddScoped<IStageHandler, RepairHandler>();
        services.AddScoped<QueueProcessor>();
        services.AddSingleton<IIssuePublisher, FakePublisher>();
        services.AddScoped<PublicationSender>();
        services.AddSingleton<IPatchPublisher, FakePatchPublisher>();
        services.AddScoped<PatchSender>();
        services.AddScoped<IssueWatcher>();
        return services;
    }

    /// <summary>Everything that sends messages to other servers or gets events from them.</summary>
    public static IServiceCollection AddIntegrations(this IServiceCollection services, IntegrationOptions options, PortalAddress portal)
    {
        services.AddSingleton(options);
        services.AddSingleton(portal);
        services.AddSingleton<ISecretStore, FileSecrets>();
        services.AddSingleton<OutgoingHttp>();
        services.AddSingleton<ProjectClient>();
        services.AddSingleton<IIssuePublisher, GitHubPublisher>();
        services.AddSingleton<IIssuePublisher, GitLabPublisher>();
        services.AddSingleton<IPatchPublisher, GitHubPatchPublisher>();
        services.AddSingleton<IPatchPublisher, GitLabPatchPublisher>();
        services.AddSingleton<INotificationChannel, NotificationClient>();
        services.AddScoped<NotificationSender>();
        return services;
    }
}
