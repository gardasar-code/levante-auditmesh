using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Infrastructure.Settings;
using Levante.AuditMesh.Persistence.Postgres;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Levante.AuditMesh.Host.Background;

/// <summary>
/// Reads the settings file at the start and stores it when the database is ready. With an invalid file the Host does not start; while
/// the settings are not stored it is not ready.
/// </summary>
internal sealed partial class SettingsLoader(
    IConfiguration configuration, ISettingsReader reader, IServiceScopeFactory scopes, StartupGate gate, HostRole role, ILogger<SettingsLoader> logger)
    : BackgroundService, IHealthCheck
{
    public const string FileKey = "Settings:File";

    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(2);

    private IReadOnlyList<WorkspaceSettings> _workspaces = [];

    public static void Register(IServiceCollection services)
    {
        services.AddSingleton<IScheduleRules, QuartzScheduleRules>();
        services.AddSingleton<SettingsNormalizer>();
        services.AddSingleton<ISettingsReader>(static provider =>
            new YamlSettingsReader(provider.GetRequiredService<SettingsNormalizer>(), Environment.GetEnvironmentVariable));
        services.AddSingleton<SettingsLoader>();
        services.AddHostedService(static provider => provider.GetRequiredService<SettingsLoader>());
    }

    public override async Task StartAsync(CancellationToken cancellationToken)
    {
        // Only one process writes the settings. Otherwise two files would replace each other with every start.
        if (!role.IsWorker && configuration[FileKey] is { Length: > 0 } file)
        {
            var result = reader.Read(await File.ReadAllTextAsync(file, cancellationToken));
            _workspaces = result.IsValid
                ? result.Workspaces
                : throw new InvalidOperationException(
                    $"The settings file has {result.Problems.Count} problem(s):\n{string.Join('\n', result.Problems)}");
        }

        await base.StartAsync(cancellationToken);
    }

    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken) =>
        Task.FromResult(gate.IsOpen ? HealthCheckResult.Healthy() : HealthCheckResult.Unhealthy("The settings are not stored yet."));

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!gate.IsOpen)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                if (await scope.ServiceProvider.GetRequiredService<SchemaMigrator>().FindProblemAsync(stoppingToken) is null)
                {
                    var store = scope.ServiceProvider.GetRequiredService<ISettingsStore>();
                    foreach (var workspace in _workspaces)
                    {
                        LogApplied(workspace.Id.Value, await store.ApplyAsync(workspace, stoppingToken));
                    }

                    if (_workspaces.Count > 0)
                    {
                        await store.DeactivateOthersAsync([.. _workspaces.Select(static item => item.Id)], stoppingToken);
                    }

                    gate.Open();
                    return;
                }
            }
            catch (Exception exception) when (exception is System.Data.Common.DbException or InvalidOperationException)
            {
                // The readiness check of the database shows the reason.
                LogWaiting(exception.GetType().Name);
            }

            await Task.Delay(RetryDelay, stoppingToken);
        }
    }

    [LoggerMessage(LogLevel.Information, "Settings of workspace {Workspace} are current, changed: {Changed}")]
    private partial void LogApplied(string workspace, bool changed);

    [LoggerMessage(LogLevel.Debug, "Settings wait for the database: {Reason}")]
    private partial void LogWaiting(string reason);
}
