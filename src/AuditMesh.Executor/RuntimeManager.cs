using System.Collections.Concurrent;
using Levante.AuditMesh.Sandbox;

namespace Levante.AuditMesh.Executor;

internal enum UpdatePolicy
{
    /// <summary>One version of the settings. Without a version nothing is ever installed.</summary>
    Pinned,

    /// <summary>The newest compatible version, looked for once when the executor starts.</summary>
    OnStart,

    /// <summary>The same, repeated.</summary>
    Scheduled,

    /// <summary>Only when an operator asks.</summary>
    Manual,
}

internal sealed record UpdateOptions
{
    /// <summary>codex or claude.</summary>
    public string Program { get; init; } = string.Empty;

    public UpdatePolicy Policy { get; init; }

    /// <summary>For the policy Pinned.</summary>
    public string? Version { get; init; }

    /// <summary>For the policy Scheduled.</summary>
    public int Hours { get; init; } = 24;

    public IEnumerable<string> Validate()
    {
        if (!AgentProgram.All.TryGetValue(Program, out var program))
        {
            yield return $"Program is one of: {string.Join(", ", AgentProgram.All.Keys)}.";
        }
        else if (Version is not null && (Policy != UpdatePolicy.Pinned || AgentProgram.ParseVersion(Version) is not { } version || !program.Supports(version)))
        {
            yield return $"Version is only for the policy Pinned, from {program.Lowest} and below {program.Below}.";
        }

        if (!Enum.IsDefined(Policy) || Hours is < 1 or > 24 * 30)
        {
            yield return "Policy is not known, or Hours is not from 1 to 720.";
        }
    }
}

/// <summary>
/// Brings another version of a program into use: signed package, new image, rehearsal, one step to activate it. Until that step nothing
/// changes for jobs, and whatever goes wrong before leaves the version that works.
/// </summary>
internal sealed partial class RuntimeManager(
    ExecutorOptions options, RuntimeStore store, PackageRegistry registry, JobRunner runner, Workspace workspace, TimeProvider time, ILogger<RuntimeManager> logger) : IDisposable
{
    private static readonly TimeSpan Retry = TimeSpan.FromHours(1);
    private static readonly TimeSpan Limit = TimeSpan.FromMinutes(30);

    private readonly ConcurrentDictionary<string, DateTimeOffset?> _next = new();
    private readonly SemaphoreSlim _one = new(1, 1);
    private bool _started;

    /// <summary>Null: the recipe has no updates.</summary>
    public RuntimeState? Describe(string recipe) => options.Recipes.GetValueOrDefault(recipe)?.Updates is { } updates && store.Find(recipe) is { } state
        ? new RuntimeState(updates.Policy.ToString(), state.Active.Version, state.Previous?.Version, state.Attempt, state.Events)
        : null;

    /// <summary>Names of recipes whose last update failed. They work with the version from before.</summary>
    public IReadOnlyList<string> Failing => [.. Managed.Where(name => store.Find(name)?.Events is [{ Kind: RuntimeEventKind.Failed }, ..])];

    private IEnumerable<string> Managed => options.Recipes.Where(static item => item.Value.Updates is not null).Select(static item => item.Key);

    /// <summary>Does what is due. Called when jobs can run: a rehearsal is a job.</summary>
    public async Task MaintainAsync(CancellationToken ct)
    {
        if (!Managed.Any())
        {
            return;
        }

        if (!_started)
        {
            CleanUp();
            _started = true;
        }

        foreach (var recipe in Managed)
        {
            var updates = options.Recipes[recipe].Updates!;
            var now = time.GetUtcNow();
            if (_next.TryGetValue(recipe, out var next) && !(next <= now))
            {
                continue;
            }

            var done = await UpdateAsync(recipe, null, ct);
            _next[recipe] = updates.Policy switch
            {
                UpdatePolicy.Scheduled => now + TimeSpan.FromHours(updates.Hours),
                UpdatePolicy.Pinned when !done => now + Retry,
                _ => null,
            };
        }
    }

    /// <param name="recipe">Name of the recipe.</param>
    /// <param name="requested">A version an operator asked for. Null: what the policy says.</param>
    /// <param name="ct">Stops it. The version in use stays.</param>
    /// <returns>False: an event says what went wrong.</returns>
    public async Task<bool> UpdateAsync(string recipe, string? requested, CancellationToken ct)
    {
        var updates = options.Recipes[recipe].Updates!;
        var program = AgentProgram.All[updates.Program];
        await _one.WaitAsync(ct);
        string? version = requested;
        try
        {
            using var limited = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limited.CancelAfter(Limit);
            await MeasureAsync(recipe, program, limited.Token);
            version ??= updates.Policy switch
            {
                UpdatePolicy.Pinned => updates.Version,
                UpdatePolicy.Manual => null,
                _ => await registry.FindLatestAsync(program.Package, limited.Token),
            };
            if (version is null)
            {
                return store.Find(recipe)!.Active.Version is not null;
            }

            if (AgentProgram.ParseVersion(version) is not { } target || !program.Supports(target))
            {
                // The text comes from the registry and is not repeated.
                version = null;
                throw new UpdateException($"The version is not supported. It has to be from {program.Lowest} and below {program.Below}.");
            }

            var state = store.Find(recipe)!;
            var current = AgentProgram.ParseVersion(state.Active.Version);
            // An older version from a registry can be an attack, so only the settings or an operator go back. A bad version comes back only when asked for.
            if (current == target || (requested is null && (state.Rejected.Contains(version) || (target < current && updates.Policy != UpdatePolicy.Pinned))))
            {
                return true;
            }

            await InstallAsync(recipe, program, version, limited.Token);
            return true;
        }
        catch (Exception exception) when (exception is UpdateException or JobRefusedException or DockerException or IOException or UnauthorizedAccessException || (exception is OperationCanceledException && !ct.IsCancellationRequested))
        {
            LogFailed(recipe, version, exception);
            var reason = exception is UpdateException or JobRefusedException ? exception.Message : "The update did not finish. The log of the executor says more.";
            store.Change(recipe, state => (state with { Attempt = null }).With(store.Event(RuntimeEventKind.Failed, version, reason)));
            return false;
        }
        finally
        {
            RemoveStaging();
            _one.Release();
        }
    }

    /// <summary>Goes back to the version before. Series that began with the bad one go back too.</summary>
    /// <returns>False: there is no version before.</returns>
    public async Task<bool> RollBackAsync(string recipe, CancellationToken ct)
    {
        await _one.WaitAsync(ct);
        try
        {
            if (store.Find(recipe) is not { Previous: { } previous } state)
            {
                return false;
            }

            var bad = state.Active;
            store.Change(recipe, known => (known with
            {
                Active = previous,
                Previous = null,
                Rejected = bad.Version is { } version ? [.. known.Rejected.Where(item => item != version), version] : known.Rejected,
                Series = known.Series.Where(item => item.Value.Image != bad.Image).ToDictionary(),
            }).With(store.Event(RuntimeEventKind.RolledBack, previous.Version, $"Version {bad.Version ?? "unknown"} is not used any more.")));
            LogRolledBack(recipe, bad.Version, previous.Version);
            await RemoveUnusedAsync(ct);
            return true;
        }
        finally
        {
            _one.Release();
        }
    }

    public void Dispose() => _one.Dispose();

    /// <summary>The image of the settings does not say which version is in it. The rehearsal does, and shows that it works.</summary>
    private async Task MeasureAsync(string recipe, AgentProgram program, CancellationToken ct)
    {
        if (store.Find(recipe)!.Active is { Version: null } active)
        {
            string version;
            try
            {
                version = await RehearseAsync(recipe, program, active.Image, ct);
            }
            catch (UpdateException exception)
            {
                // An image that does not work is one more reason to install another version.
                LogFailed(recipe, null, exception);
                store.Change(recipe, state => state.With(store.Event(RuntimeEventKind.Failed, null, $"The image of the settings: {exception.Message}")));
                return;
            }

            store.Change(recipe, state => (state with { Active = active with { Version = version } }).With(store.Event(RuntimeEventKind.Measured, version)));
            LogActivated(recipe, version);
        }
    }

    private async Task InstallAsync(string recipe, AgentProgram program, string version, CancellationToken ct)
    {
        store.Change(recipe, state => state with { Attempt = version });
        var (package, packageVersion) = program.Platform(version, await workspace.FindArchitectureAsync(ct));
        var integrity = await registry.FindAsync(package, packageVersion, ct);
        Directory.CreateDirectory(store.Staging);
        var download = Path.Combine(store.Staging, "package.tgz");
        var archive = Path.Combine(store.Staging, "program.tar");
        await registry.DownloadAsync(package, packageVersion, integrity, download, ct);
        await PackageRegistry.ExtractAsync(download, program.IsProgram, program.Target, archive, ct);
        string image;
        await using (var content = File.OpenRead(archive))
        {
            image = await runner.BuildAsync(options.Recipes[recipe].Image, recipe, version, content, ct);
        }

        try
        {
            if (await RehearseAsync(recipe, program, image, ct) != version)
            {
                throw new UpdateException("The program reports another version than its package.");
            }
        }
        catch (UpdateException)
        {
            store.Change(recipe, state => state with { Rejected = [.. state.Rejected.Where(item => item != version), version] });
            await RemoveUnusedAsync(ct);
            throw;
        }

        store.Change(recipe, state => (state with
        {
            Active = new InstalledRuntime(image, version, integrity, time.GetUtcNow()),
            // One that never passed is nothing to go back to.
            Previous = state.Active.Version is null ? null : state.Active,
            Attempt = null,
            Rejected = [.. state.Rejected.Where(item => item != version)],
        }).With(store.Event(RuntimeEventKind.Activated, version, integrity)));
        LogActivated(recipe, version);
        await RemoveUnusedAsync(ct);
    }

    /// <summary>One good answer and one refusal, both invented. No provider is called, and the credential is not used.</summary>
    private async Task<string> RehearseAsync(string recipe, AgentProgram program, string image, CancellationToken ct)
    {
        var good = await runner.RehearseAsync(recipe, image, program.Success, ct);
        if (program.ReadVersion(good) is not { } version || AgentProgram.ParseVersion(version) is null || !program.IsSuccess(AgentProgram.Parse(good)))
        {
            throw new UpdateException("The rehearsal failed: the program did not give the answer in the known form.");
        }

        return program.IsRefusal(AgentProgram.Parse(await runner.RehearseAsync(recipe, image, program.Refusal, ct)))
            ? version
            : throw new UpdateException("The rehearsal failed: the program did not report a refused account in the known form.");
    }

    private void CleanUp()
    {
        RemoveStaging();
        foreach (var recipe in Managed)
        {
            if (store.Find(recipe) is { Attempt: { } version })
            {
                store.Change(recipe, state => (state with { Attempt = null }).With(store.Event(RuntimeEventKind.Interrupted, version, "The executor stopped during the update.")));
                LogInterrupted(recipe, version);
            }
        }
    }

    private void RemoveStaging()
    {
        if (Directory.Exists(store.Staging))
        {
            Directory.Delete(store.Staging, recursive: true);
        }
    }

    private async Task RemoveUnusedAsync(CancellationToken ct)
    {
        var used = Managed.SelectMany(name => store.Find(name)!.Images).ToHashSet(StringComparer.Ordinal);
        try
        {
            await workspace.RemoveImagesAsync(id => !used.Contains(id), ct);
        }
        catch (DockerException exception)
        {
            // They only take space, and the next update tries again.
            LogImagesLeft(exception);
        }
    }

    [LoggerMessage(LogLevel.Information, "Recipe {Recipe} uses version {Version}")]
    private partial void LogActivated(string recipe, string version);

    [LoggerMessage(LogLevel.Warning, "Recipe {Recipe} went back from version {Bad} to {Version}")]
    private partial void LogRolledBack(string recipe, string? bad, string? version);

    [LoggerMessage(LogLevel.Warning, "The update of recipe {Recipe} to version {Version} was interrupted")]
    private partial void LogInterrupted(string recipe, string version);

    [LoggerMessage(LogLevel.Warning, "The update of recipe {Recipe} to version {Version} failed. The version in use stays")]
    private partial void LogFailed(string recipe, string? version, Exception exception);

    [LoggerMessage(LogLevel.Warning, "Images that are not used any more were not removed")]
    private partial void LogImagesLeft(Exception exception);
}
