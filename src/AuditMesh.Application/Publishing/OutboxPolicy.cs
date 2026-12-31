namespace Levante.AuditMesh.Application.Publishing;

/// <summary>How messages to other servers are repeated.</summary>
internal static class OutboxPolicy
{
    public const int MaxAttempts = 6;

    /// <summary>Much longer than one attempt: a request that was given up has ended on the other side before the next worker looks.</summary>
    public static readonly TimeSpan Lease = TimeSpan.FromMinutes(3);
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan MinPause = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan MaxPause = TimeSpan.FromHours(1);

    public static TimeSpan Backoff(int attempts) => TimeSpan.FromSeconds(30 * Math.Pow(3, attempts - 1));

    /// <summary>A server can ask for any pause.</summary>
    public static TimeSpan Limit(TimeSpan pause) => pause < MinPause ? MinPause : pause > MaxPause ? MaxPause : pause;
}
