using Levante.AuditMesh.Application.Agents;
using Levante.AuditMesh.Application.Alerts;
using Levante.AuditMesh.Application.Artifacts;
using Levante.AuditMesh.Application.Commands;
using Levante.AuditMesh.Application.Context;
using Levante.AuditMesh.Application.Findings;
using Levante.AuditMesh.Application.Notifications;
using Levante.AuditMesh.Application.Planning;
using Levante.AuditMesh.Application.Publishing;
using Levante.AuditMesh.Application.Queries;
using Levante.AuditMesh.Application.Repairs;
using Levante.AuditMesh.Application.Runs;
using Levante.AuditMesh.Application.Semantics;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Application.Workers;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Levante.AuditMesh.Persistence.Postgres;

public static class PersistenceExtensions
{
    /// <summary>Everything of one scope shares one connection and one transaction.</summary>
    public static IServiceCollection AddPostgresPersistence(this IServiceCollection services, string connectionString)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.AddDbContext<AuditMeshDbContext>(options => Configure(options, connectionString));
        services.AddScoped<SchemaMigrator>();
        services.AddScoped<ICommandJournal, PostgresCommandJournal>();
        services.AddScoped<IApprovalStore, PostgresApprovalStore>();
        services.AddScoped<ISettingsStore, PostgresSettingsStore>();
        services.AddScoped<IRunStore, PostgresRunStore>();
        services.AddScoped<IAuditReader, PostgresAuditReader>();
        services.AddScoped<IOverviewReader, PostgresOverviewReader>();
        services.AddScoped<IHistoryReader, PostgresHistoryReader>();
        services.AddScoped<IPlanStore, PostgresPlanStore>();
        services.AddScoped<ICodeFactsStore, PostgresCodeFactsStore>();
        services.AddScoped<IAlertStore, PostgresAlertStore>();
        services.AddScoped<IAgentCallStore, PostgresAgentStore>();
        services.AddScoped<ICandidateStore, PostgresAgentStore>();
        services.AddScoped<IArtifactStore, PostgresArtifactStore>();
        services.AddScoped<IRetentionStore, PostgresArtifactStore>();
        services.AddScoped<IFindingStore, PostgresFindingStore>();
        services.AddScoped<IPublicationStore, PostgresPublicationStore>();
        services.AddScoped<IPatchStore, PostgresPatchStore>();
        services.AddScoped<INotificationStore, PostgresNotificationStore>();
        services.AddScoped<IScheduleStore, PostgresScheduleStore>();
        services.AddScoped<IConnectionStore, PostgresConnectionStore>();
        services.AddScoped<ISystemReader, PostgresSystemReader>();
        services.AddScoped<IAlertHistory, PostgresSystemReader>();
        services.AddScoped<IWorkerStore, PostgresWorkerStore>();
        services.AddScoped<ITaskQueue, PostgresTaskQueue>();
        services.AddSingleton<ITaskLease, PostgresTaskLease>();
        return services;
    }

    private static void Configure(DbContextOptionsBuilder options, string connectionString) => options
        .UseNpgsql(connectionString, static npgsql => npgsql
            .MigrationsHistoryTable(AuditMeshDbContext.MigrationsTable, AuditMeshDbContext.Schema)
            .SetPostgresVersion(18, 0))
        .UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking);

    /// <summary>For "dotnet ef migrations add". No connection is opened.</summary>
    private sealed class DesignTimeFactory : IDesignTimeDbContextFactory<AuditMeshDbContext>
    {
        public AuditMeshDbContext CreateDbContext(string[] args)
        {
            var options = new DbContextOptionsBuilder<AuditMeshDbContext>();
            Configure(options, "Host=localhost");
            return new AuditMeshDbContext(options.Options);
        }
    }
}
