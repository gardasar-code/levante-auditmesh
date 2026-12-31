using System.Globalization;

namespace Levante.AuditMesh.Application.Settings;

/// <param name="Path">Place in the file, for example <c>workspaces[0].repositories[1].source</c>.</param>
/// <param name="Message">What is wrong and what is expected. It never repeats a value that can be a credential.</param>
/// <param name="Line">Line of the file, if known.</param>
public sealed record SettingsProblem(string Path, string Message, int? Line = null)
{
    public override string ToString() =>
        (Line is { } line ? string.Create(CultureInfo.InvariantCulture, $"line {line}, ") : string.Empty) + $"{Path}: {Message}";
}

public sealed record SettingsResult(IReadOnlyList<WorkspaceSettings> Workspaces, IReadOnlyList<SettingsProblem> Problems)
{
    public bool IsValid => Problems.Count == 0;
}

/// <summary>Reads and checks a settings file. Either everything is valid or nothing is used.</summary>
public interface ISettingsReader
{
    SettingsResult Read(string text);
}

public interface IScheduleRules
{
    bool IsValidCron(string cron);

    /// <summary>The next moments after <paramref name="after"/>, fewer when there are no more. The cron and the time zone have to be valid.</summary>
    IReadOnlyList<DateTimeOffset> ListNext(string cron, string timeZone, DateTimeOffset after, int count);
}

public interface ISettingsStore
{
    /// <summary>
    /// Makes the settings current. What is missing in them becomes inactive and keeps its history. Returns false when nothing
    /// changed.
    /// </summary>
    Task<bool> ApplyAsync(WorkspaceSettings settings, CancellationToken ct);

    /// <summary>Stops the schedules of workspaces that are no longer in the file. Their history stays.</summary>
    Task DeactivateOthersAsync(IReadOnlyList<Domain.WorkspaceId> current, CancellationToken ct);

    /// <summary>Only workspaces that are in the settings file now.</summary>
    Task<IReadOnlyList<WorkspaceSettings>> ListCurrentAsync(CancellationToken ct);

    /// <summary>Also a workspace that was removed from the file: its history stays readable.</summary>
    Task<WorkspaceSettings?> FindAsync(Domain.WorkspaceId workspace, CancellationToken ct);
}
