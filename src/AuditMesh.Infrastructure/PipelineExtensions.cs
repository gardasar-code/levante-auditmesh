using Levante.AuditMesh.Application.Agents;
using Levante.AuditMesh.Application.Planning;
using Levante.AuditMesh.Application.Runs;
using Levante.AuditMesh.Application.Sources;
using Levante.AuditMesh.Infrastructure.Agents;
using Levante.AuditMesh.Infrastructure.Sources;
using Microsoft.Extensions.DependencyInjection;

namespace Levante.AuditMesh.Infrastructure;

public static class PipelineExtensions
{
    /// <summary>The stages of an audit and everything they need except the database.</summary>
    public static IServiceCollection AddAuditPipeline(this IServiceCollection services, SourceOptions sources, QueueOptions queue)
    {
        services.AddSingleton(sources);
        services.AddSingleton(queue);
        services.AddSingleton<ISourceStore, GitSourceStore>();
        // The only provider until the sandbox exists (ADR-006).
        services.AddSingleton<IAgentProvider, FakeAgentProvider>();
        services.AddScoped<AgentRunner>();
        services.AddScoped<IStageHandler, AcquireHandler>();
        services.AddScoped<IStageHandler, PlanHandler>();
        services.AddScoped<IStageHandler, AnalyzeHandler>();
        services.AddScoped<QueueProcessor>();
        return services;
    }
}
