using Levante.AuditMesh.Application.Agents;
using Levante.AuditMesh.Application.Alerts;
using Levante.AuditMesh.Application.Artifacts;
using Levante.AuditMesh.Application.Context;
using Levante.AuditMesh.Application.Findings;
using Levante.AuditMesh.Application.Graph;
using Levante.AuditMesh.Application.Notifications;
using Levante.AuditMesh.Application.Publishing;
using Levante.AuditMesh.Application.Queries;
using Levante.AuditMesh.Application.Runs;
using Levante.AuditMesh.Application.Semantics;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Host.Mcp;
using Levante.AuditMesh.Infrastructure;
using Levante.AuditMesh.Infrastructure.Artifacts;
using Levante.AuditMesh.Infrastructure.Context;
using Levante.AuditMesh.Infrastructure.Execution;
using Levante.AuditMesh.Infrastructure.Integrations;
using Levante.AuditMesh.Infrastructure.Sources;
using Npgsql;
using Quartz;

namespace Levante.AuditMesh.Host.Background;

internal static class BackgroundExtensions
{
    private const string TablePrefix = "quartz.qrtz_";

    public static void AddBackgroundWork(this WebApplicationBuilder builder, string connectionString)
    {
        SettingsLoader.Register(builder.Services);
        builder.Services.AddSingleton<StartupGate>();
        builder.Services.AddScoped<RunCommands>();
        builder.Services.AddScoped<ScheduleCommands>();
        builder.Services.AddScoped<FindingCommands>();
        builder.Services.AddScoped<Publications>();
        builder.Services.AddScoped<AlertImports>();
        builder.Services.AddScoped<ProviderCommands>();
        builder.Services.AddScoped<Connections>();
        builder.Services.AddScoped<SystemMonitor>();
        builder.Services.AddScoped<SystemQueries>();
        builder.Services.AddScoped<GraphReader>();
        builder.Services.AddScoped<AuditQueries>();
        builder.Services.AddScoped<OverviewQueries>();
        builder.Services.AddScoped<HistoryQueries>();
        builder.Services.AddSingleton(ReadRetention(builder.Configuration));
        builder.Services.AddAuditPipeline(
            builder.Configuration.GetSection("Sources").Get<SourceOptions>() ?? new SourceOptions(),
            builder.Configuration.GetSection("Artifacts").Get<ArtifactOptions>() ?? new ArtifactOptions(),
            builder.Configuration.GetSection("Queue").Get<QueueOptions>() ?? new QueueOptions(),
            builder.Configuration.GetSection("Context").Get<ContextOptions>() ?? new ContextOptions(),
            builder.Configuration.GetSection("Sandbox").Get<SandboxOptions>() ?? new SandboxOptions(),
            ReadLimits(builder.Configuration),
            ReadSemantics(builder.Configuration));
        builder.Services.AddIntegrations(
            builder.Configuration.GetSection("Integrations").Get<IntegrationOptions>(static bind => bind.ErrorOnUnknownConfiguration = true) ?? new IntegrationOptions(),
            new PortalAddress(builder.Configuration[$"{McpOptions.Section}:{nameof(McpOptions.PortalUrl)}"]));
        if (connectionString.Length == 0)
        {
            return;
        }

        builder.Services.AddQuartz(quartz => Configure(quartz, connectionString));
        builder.Services.AddHostedService<SchedulerService>();
        builder.Services.AddHostedService<QueueWorker>();
        builder.Services.AddHostedService<PublicationWorker>();
        builder.Services.AddHostedService<NotificationWorker>();
        builder.Services.AddSingleton<SystemWatch>().AddHostedService(static services => services.GetRequiredService<SystemWatch>());
    }

    /// <summary>A mistyped limit would be no limit, so it stops the start.</summary>
    private static AgentOptions ReadLimits(ConfigurationManager configuration)
    {
        var options = configuration.GetSection("Agents").Get<AgentOptions>(static bind => bind.ErrorOnUnknownConfiguration = true) ?? new AgentOptions();
        var problems = options.Validate().Concat(options.Limits.Keys.Concat(options.Enabled).Except(SettingsNormalizer.Providers).Select(static name => $"Agents: there is no provider '{name}'.")).ToList();
        return problems.Count == 0 ? options : throw new InvalidOperationException(string.Join('\n', problems));
    }

    /// <summary>A mistyped name would keep files longer or shorter than somebody decided, so it stops the start.</summary>
    private static RetentionOptions ReadRetention(ConfigurationManager configuration)
    {
        var options = configuration.GetSection("Retention").Get<RetentionOptions>(static bind => bind.ErrorOnUnknownConfiguration = true) ?? new RetentionOptions();
        var problems = options.Validate().ToList();
        return problems.Count == 0 ? options : throw new InvalidOperationException(string.Join('\n', problems));
    }

    private static SemanticOptions ReadSemantics(ConfigurationManager configuration)
    {
        var options = configuration.GetSection("Semantics").Get<SemanticOptions>(static bind => bind.ErrorOnUnknownConfiguration = true) ?? new SemanticOptions();
        var problems = options.Validate().ToList();
        return problems.Count == 0 ? options : throw new InvalidOperationException(string.Join('\n', problems));
    }

    /// <summary>The tables of Quartz are created by Quartz itself, in the migration step only.</summary>
    public static async Task ProvisionSchedulerAsync(string connectionString, CancellationToken ct)
    {
        await using (var source = NpgsqlDataSource.Create(connectionString))
        await using (var command = source.CreateCommand("CREATE SCHEMA IF NOT EXISTS quartz"))
        {
            await command.ExecuteNonQueryAsync(ct);
        }

        await using var services = new ServiceCollection()
            .AddLogging()
            .AddQuartz(quartz => Configure(quartz, connectionString, provision: true))
            .BuildServiceProvider();
        var scheduler = await services.GetRequiredService<ISchedulerFactory>().GetScheduler(ct);
        await scheduler.Shutdown(waitForJobsToComplete: false, ct);
    }

    private static void Configure(IQuartzBuilder quartz, string connectionString, bool provision = false) => quartz.UsePersistentStore(store =>
    {
        store.UsePostgres(connectionString);
        store.UseSystemTextJsonSerializer();
        store.ConfigureStore(static options => options.TablePrefix = TablePrefix);
        if (provision)
        {
            store.ProvisionSchema();
        }
    });
}
