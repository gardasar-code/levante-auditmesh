using System.Diagnostics.Metrics;
using Levante.AuditMesh.Application;
using Levante.AuditMesh.Application.Sources;
using Levante.AuditMesh.Infrastructure.Sources;

namespace Levante.AuditMesh.Host.Background;

/// <summary>Measures the mirrors of this process and removes those nobody uses. Every process does it: each can have a directory of its own.</summary>
internal sealed partial class SourceCacheWatch : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(5);

    private readonly ISourceCache _cache;
    private readonly SourceOptions _options;
    private readonly TimeProvider _time;
    private readonly ILogger<SourceCacheWatch> _logger;
    private readonly Counter<int> _removed;
    private volatile SourceCacheState? _last;

    public SourceCacheWatch(ISourceCache cache, SourceOptions options, IMeterFactory meters, TimeProvider time, ILogger<SourceCacheWatch> logger)
    {
        (_cache, _options, _time, _logger) = (cache, options, time, logger);
        var meter = meters.Create(AuditTelemetry.Name);
        _removed = meter.CreateCounter<int>("auditmesh.sources.removed", "{mirror}", "Mirrors removed because nobody used them.");
        meter.CreateObservableGauge("auditmesh.sources.size", () => Report(_last?.Bytes), "By", "Size of the mirrors of this process.");
        meter.CreateObservableGauge("auditmesh.sources.free", () => Report(_last?.FreeBytes), "By", "Free space where they are.");

        static IEnumerable<Measurement<long>> Report(long? value) => value is { } known ? [new(known)] : [];
    }

    /// <summary>Null: not measured yet, or it was not possible.</summary>
    public SourceCacheState? Last => _last;

    /// <summary>One look.</summary>
    public void Check(CancellationToken ct)
    {
        try
        {
            if (_cache.RemoveUnused(_time.GetUtcNow().AddDays(-_options.UnusedDays), ct) is > 0 and var removed)
            {
                _removed.Add(removed);
                LogRemoved(removed);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            LogFailed(exception);
        }

        try
        {
            _last = _cache.Measure(ct);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _last = null;
            LogFailed(exception);
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield();
        using var timer = new PeriodicTimer(Interval, _time);
        do
        {
            Check(stoppingToken);
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    [LoggerMessage(LogLevel.Information, "{Count} unused mirrors were removed")]
    private partial void LogRemoved(int count);

    [LoggerMessage(LogLevel.Error, "The mirrors cannot be measured or removed, trying again")]
    private partial void LogFailed(Exception exception);
}
