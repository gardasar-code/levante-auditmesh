using Levante.AuditMesh.Application.Planning;
using Levante.AuditMesh.Application.Runs;
using Levante.AuditMesh.Application.Sources;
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
        builder.Services.AddSingleton(builder.Configuration.GetSection("Queue").Get<QueueOptions>() ?? new QueueOptions());
        builder.Services.AddScoped<RunCommands>();
        builder.Services.AddScoped<QueueProcessor>();
        builder.Services.AddSingleton(builder.Configuration.GetSection("Sources").Get<SourceOptions>() ?? new SourceOptions());
        builder.Services.AddSingleton<ISourceStore, GitSourceStore>();
        builder.Services.AddScoped<IStageHandler, AcquireHandler>();
        builder.Services.AddScoped<IStageHandler, PlanHandler>();
        if (connectionString.Length == 0)
        {
            return;
        }

        builder.Services.AddQuartz(quartz => Configure(quartz, connectionString));
        builder.Services.AddHostedService<SchedulerService>();
        builder.Services.AddHostedService<QueueWorker>();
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
