using System.Diagnostics.Metrics;
using Levante.AuditMesh.Application;
using Levante.AuditMesh.Application.Artifacts;
using Levante.AuditMesh.Application.Queries;
using Levante.AuditMesh.Domain.Findings;
using Levante.AuditMesh.Domain.Runs;

namespace Levante.AuditMesh.Host.Background;

/// <summary>Publishes the state of the installation as metrics, writes the begin and the end of an alert into the log and removes expired files.</summary>
internal sealed partial class SystemWatch : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan Cleaning = TimeSpan.FromHours(1);

    private readonly IServiceScopeFactory _scopes;
    private readonly StartupGate _gate;
    private readonly TimeProvider _time;
    private readonly ILogger<SystemWatch> _logger;
    private readonly Counter<int> _removed;
    private volatile Snapshot? _last;

    public SystemWatch(IServiceScopeFactory scopes, StartupGate gate, IMeterFactory meters, TimeProvider time, ILogger<SystemWatch> logger)
    {
        (_scopes, _gate, _time, _logger) = (scopes, gate, time, logger);
        var meter = meters.Create(AuditTelemetry.Name);
        _removed = meter.CreateCounter<int>("auditmesh.artifacts.removed", "{file}", "Files removed after their retention.");
        // Nothing is reported while the state is unknown: the last value would look like the present one.
        Watch("auditmesh.queue.tasks", "{task}", "Tasks by state.", static item =>
        [
            new(item.State.Queue.Waiting, new KeyValuePair<string, object?>("state", "waiting")), new(item.State.Queue.Later, new KeyValuePair<string, object?>("state", "later")),
            new(item.State.Queue.Running, new KeyValuePair<string, object?>("state", "running")), new(item.State.Queue.Lost, new KeyValuePair<string, object?>("state", "lost")),
        ]);
        Watch("auditmesh.queue.wait", "s", "How long the first task has been waiting.", static item => [new((long)(item.State.At - (item.State.Queue.OldestWaitingAt ?? item.State.At)).TotalSeconds)]);
        Watch("auditmesh.runs", "{run}", "Audits by status.", static item => Label(item.Runs));
        Watch("auditmesh.findings", "{finding}", "Findings by status.", static item => Label(item.Findings));
        Watch("auditmesh.artifacts.size", "By", "Size of reports and evidence.", static item => [new(item.State.Storage.Bytes)]);
        Watch("auditmesh.artifacts.free", "By", "Free space where they are.", static item => item.State.Storage.FreeBytes is { } free ? [new(free)] : []);
        Watch("auditmesh.alerts", "{alert}", "1 while a person is needed.", static item => Label(Enum.GetValues<SystemAlert>().ToDictionary(static alert => alert, alert => item.State.Alerts.Contains(alert) ? 1 : 0)));

        void Watch(string name, string unit, string description, Func<Snapshot, IEnumerable<Measurement<long>>> read) =>
            meter.CreateObservableGauge(name, () => _last is { } last ? read(last) : [], unit, description);

        static IEnumerable<Measurement<long>> Label<T>(IReadOnlyDictionary<T, int> counts)
            where T : struct, Enum => counts.Select(static item => new Measurement<long>(item.Value, new KeyValuePair<string, object?>("status", AuditTelemetry.Label(item.Key))));
    }

    /// <summary>One look at the state.</summary>
    public async Task MeasureAsync(CancellationToken ct)
    {
        await using var scope = _scopes.CreateAsyncScope();
        var reader = scope.ServiceProvider.GetRequiredService<ISystemReader>();
        var state = await scope.ServiceProvider.GetRequiredService<SystemMonitor>().ReadAsync(ct);
        IReadOnlyList<SystemAlert> before = _last?.State.Alerts ?? [];
        _last = new Snapshot(state, await reader.CountRunsAsync(ct), await reader.CountFindingsAsync(ct));
        // An older or newer schema may not have the table.
        if (state.Schema.Current)
        {
            await scope.ServiceProvider.GetRequiredService<IAlertHistory>().RecordAsync(state.Alerts, state.At, state.At - SystemMonitor.History, ct);
        }

        foreach (var alert in state.Alerts.Except(before))
        {
            LogBegan(alert);
        }

        foreach (var alert in before.Except(state.Alerts))
        {
            LogEnded(alert);
        }
    }

    public async Task CleanAsync(CancellationToken ct)
    {
        await using var scope = _scopes.CreateAsyncScope();
        if (await scope.ServiceProvider.GetRequiredService<RetentionService>().RemoveExpiredAsync(ct) is > 0 and var removed)
        {
            _removed.Add(removed);
            LogRemoved(removed);
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await _gate.WaitAsync(stoppingToken);
        await Task.WhenAll(RepeatAsync(CleanAsync, Cleaning, stoppingToken), RepeatAsync(MeasureAsync, Interval, stoppingToken));
    }

    private async Task RepeatAsync(Func<CancellationToken, Task> work, TimeSpan interval, CancellationToken ct)
    {
        using var timer = new PeriodicTimer(interval, _time);
        do
        {
            try
            {
                await work(ct);
            }
            catch (Exception exception) when (!ct.IsCancellationRequested)
            {
                if (work == MeasureAsync)
                {
                    _last = null;
                }

                LogFailed(exception);
            }
        }
        while (await timer.WaitForNextTickAsync(ct));
    }

    [LoggerMessage(LogLevel.Warning, "Alert {Alert} began")]
    private partial void LogBegan(SystemAlert alert);

    [LoggerMessage(LogLevel.Information, "Alert {Alert} ended")]
    private partial void LogEnded(SystemAlert alert);

    [LoggerMessage(LogLevel.Information, "{Count} expired files were removed")]
    private partial void LogRemoved(int count);

    [LoggerMessage(LogLevel.Error, "The state of the installation cannot be kept up, trying again")]
    private partial void LogFailed(Exception exception);

    private sealed record Snapshot(SystemView State, IReadOnlyDictionary<RunStatus, int> Runs, IReadOnlyDictionary<FindingStatus, int> Findings);
}
