using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Levante.AuditMesh.Sandbox;

namespace Levante.AuditMesh.Executor;

/// <summary>Runs jobs of known recipes. There is no way to run one without the isolation.</summary>
internal sealed partial class JobRunner(DockerEngine docker, Workspace workspace, RuntimeStore runtimes, ExecutorOptions options, TimeProvider clock, ILogger<JobRunner> logger) : IDisposable
{
    private static readonly TimeSpan CheckInterval = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan PrepareTimeout = TimeSpan.FromMinutes(2);

    /// <summary>Name of the metrics.</summary>
    public const string Telemetry = "Levante.AuditMesh.Executor";

    private static readonly Meter Meter = new(Telemetry);
    private static readonly Histogram<double> Jobs = Meter.CreateHistogram<double>("auditmesh.sandbox.job.duration", "s", "Jobs by recipe and outcome.");
    private static readonly Gauge<int> Isolated = Meter.CreateGauge<int>("auditmesh.sandbox.isolated", description: "1 while the isolation is confirmed and jobs are accepted.");

    private readonly DockerEngine _docker = docker;
    private readonly Workspace _workspace = workspace;
    private readonly ExecutorOptions _options = options;
    private readonly ConcurrentDictionary<Guid, byte> _active = new();
    private readonly SemaphoreSlim _slots = new(options.MaxJobs, options.MaxJobs);
    private volatile Isolation _isolation = new("The isolation is not checked yet.", Refusal.Later, string.Empty, 0);

    /// <summary>Why jobs are refused now. Null: they are accepted.</summary>
    public string? Problem => _isolation.Problem;

    public async Task<RecipeState?> FindRecipeAsync(string name, CancellationToken ct)
    {
        if (!_options.Recipes.TryGetValue(name, out var recipe))
        {
            return null;
        }

        try
        {
            var image = await _workspace.FindImageAsync(runtimes.Find(name)?.Active.Image ?? recipe.Image, ct);
            _ = await ReadCredentialAsync(recipe, ct);
            return new RecipeState(name, image, recipe.Provider is not null, Problem);
        }
        catch (JobRefusedException exception)
        {
            return new RecipeState(name, recipe.Image, recipe.Provider is not null, exception.Message);
        }
        catch (DockerException exception)
        {
            LogEngineFailed(exception);
            return new RecipeState(name, recipe.Image, recipe.Provider is not null, "The container engine did not answer.");
        }
    }

    /// <summary>Removes leftovers and measures the isolation again when it is time or when the engine is another one.</summary>
    public async Task MaintainAsync(CancellationToken ct)
    {
        string? engine = null;
        try
        {
            engine = await _workspace.CheckEngineAsync(ct);
            await _workspace.RemoveOrphansAsync(_active.ContainsKey, ct);
            if (_isolation.Problem is null && _isolation.Engine == engine && clock.GetElapsedTime(_isolation.CheckedAt) < CheckInterval)
            {
                return;
            }

            var problems = await MeasureAsync(ct);
            SetIsolation(problems.Length == 0 ? null : problems, engine);
        }
        catch (Exception exception) when (exception is JobRefusedException or DockerException)
        {
            SetIsolation(exception.Message, engine, exception is DockerException ? Refusal.Later : Refusal.Unavailable);
        }
    }

    /// <summary>Everything is prepared before it returns. The caller reads the events and disposes the job.</summary>
    /// <exception cref="JobRefusedException">The job did not start and left nothing behind.</exception>
    public async Task<RunningJob> StartAsync(Guid id, string recipeName, Guid? series, Stream archive, CancellationToken ct)
    {
        if (!_options.Recipes.TryGetValue(recipeName, out var recipe))
        {
            throw new JobRefusedException(Refusal.UnknownRecipe, "There is no such recipe.");
        }

        RequireIsolation();
        if (!_slots.Wait(0, CancellationToken.None))
        {
            throw new JobRefusedException(Refusal.Busy, "All places are taken.");
        }

        if (!_active.TryAdd(id, 0))
        {
            _slots.Release();
            throw new JobRefusedException(Refusal.Duplicate, "A job with this identifier is running.");
        }

        return await StartAsync(new RunningJob(this, id, recipeName, recipe, () => runtimes.Choose(recipeName, series)), id, recipeName, archive, ct);
    }

    /// <summary>Runs an image that is not in use yet, in the same sandbox as every job. An invented provider answers.</summary>
    /// <returns>What it printed.</returns>
    /// <exception cref="JobRefusedException">The job did not start.</exception>
    public async Task<IReadOnlyList<string>> RehearseAsync(string recipeName, string image, CannedAnswer canned, CancellationToken ct)
    {
        RequireIsolation();
        var id = Guid.NewGuid();
        var recipe = _options.Recipes[recipeName] with { TimeoutSeconds = 60 };
        await using var archive = await InputArchive.CreateAsync(AgentProgram.Question.Select(static item => new InputFile(item.Path, Encoding.UTF8.GetBytes(item.Text))), ct);
        await _slots.WaitAsync(ct);
        _active.TryAdd(id, 0);
        await using var job = await StartAsync(new RunningJob(this, id, recipeName, recipe, () => image, canned), id, recipeName, archive, ct);
        List<string> lines = [];
        await foreach (var item in job.ReadAsync(ct))
        {
            if (item is SandboxEvent.Output output)
            {
                lines.Add(output.Line);
            }
        }

        return lines;
    }

    /// <summary>A new image with another version of the program.</summary>
    public async Task<string> BuildAsync(string image, string recipe, string version, Stream program, CancellationToken ct)
    {
        var id = Guid.NewGuid();
        _active.TryAdd(id, 0);
        try
        {
            return await _workspace.BuildImageAsync(id, image, recipe, version, program, ct);
        }
        finally
        {
            await RemoveAsync(id);
            _active.TryRemove(id, out _);
        }
    }

    public void Dispose() => _slots.Dispose();

    private async Task<RunningJob> StartAsync(RunningJob job, Guid id, string recipeName, Stream archive, CancellationToken ct)
    {
        try
        {
            await job.StartAsync(archive, ct);
            LogStarted(id, recipeName);
            return job;
        }
        catch (Exception exception)
        {
            await job.DisposeAsync();
            if (exception is DockerException || (exception is OperationCanceledException && !ct.IsCancellationRequested))
            {
                LogEngineFailed(exception);
                throw new JobRefusedException(Refusal.Later, "The container engine could not start the job.");
            }

            throw;
        }
    }

    private void RequireIsolation()
    {
        if (Problem is { } problem)
        {
            throw new JobRefusedException(_isolation.Refusal, problem);
        }
    }

    private void SetIsolation(string? problem, string? engine, Refusal refusal = Refusal.Unavailable)
    {
        if (problem != _isolation.Problem)
        {
            LogIsolation(problem ?? "confirmed");
        }

        Isolated.Record(problem is null ? 1 : 0);
        _isolation = new Isolation(problem, refusal, engine ?? string.Empty, clock.GetTimestamp());
    }

    private async Task<string> MeasureAsync(CancellationToken ct)
    {
        var id = Guid.NewGuid();
        _active.TryAdd(id, 0);
        try
        {
            await _workspace.FindImageAsync(_options.Image, ct);
            await using var archive = await InputArchive.CreateAsync([new InputFile(IsolationCheck.File, "readable"u8.ToArray())], ct);
            var volume = await _workspace.CreateInputAsync(id, _options.Image, archive, ct);
            var network = await _workspace.CreateNetworkAsync(id, ct);
            await _workspace.CreateCheckAsync(id, volume, network, ct);
            using var output = await _docker.AttachAsync(Workspace.SandboxName(id), ct);
            await _docker.PostAsync($"containers/{Workspace.SandboxName(id)}/start", null, ct);
            using var limited = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limited.CancelAfter(TimeSpan.FromSeconds(60));
            var lines = new List<string>();
            try
            {
                await foreach (var (_, line) in output.ReadLinesAsync(64 * 1024, limited.Token))
                {
                    lines.Add(line);
                }

                var exitCode = await _docker.WaitAsync(Workspace.SandboxName(id), limited.Token);
                return exitCode == 0 ? string.Empty : $"The isolation does not work. {string.Join(' ', lines)}".TrimEnd();
            }
            catch (Exception exception) when (exception is OutputLimitException or IOException || (exception is OperationCanceledException && !ct.IsCancellationRequested))
            {
                return "The check of the isolation did not finish.";
            }
        }
        finally
        {
            await RemoveAsync(id);
            _active.TryRemove(id, out _);
        }
    }

    private static async Task<string?> ReadCredentialAsync(Recipe recipe, CancellationToken ct)
    {
        if (recipe.Provider is not { } provider)
        {
            return null;
        }

        try
        {
            if ((await File.ReadAllTextAsync(provider.CredentialFile, ct)).Trim() is { Length: > 0 } credential && !credential.Any(char.IsControl))
            {
                return provider.Prefix + credential;
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The same answer as for an empty file: the path is known to the operator and is not told to a caller.
        }

        throw new JobRefusedException(Refusal.Unavailable, "The credential of the recipe is missing.");
    }

    /// <summary>Does not depend on the caller, who may be gone. What stays is removed by <see cref="MaintainAsync"/>.</summary>
    private async Task RemoveAsync(Guid id)
    {
        using var limited = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try
        {
            await _workspace.RemoveAsync(id, limited.Token);
        }
        catch (Exception exception) when (exception is DockerException or OperationCanceledException)
        {
            LogCleanupFailed(id, exception);
        }
    }

    [LoggerMessage(LogLevel.Information, "Job {Job} started with the recipe {Recipe}")]
    private partial void LogStarted(Guid job, string recipe);

    [LoggerMessage(LogLevel.Information, "Job {Job} ended: {Outcome}")]
    private partial void LogEnded(Guid job, SandboxOutcome? outcome);

    [LoggerMessage(LogLevel.Warning, "Isolation: {State}")]
    private partial void LogIsolation(string state);

    [LoggerMessage(LogLevel.Warning, "The container engine failed")]
    private partial void LogEngineFailed(Exception exception);

    [LoggerMessage(LogLevel.Warning, "Not everything of the job {Job} was removed. It will be tried again")]
    private partial void LogCleanupFailed(Guid job, Exception exception);

    private sealed record Isolation(string? Problem, Refusal Refusal, string Engine, long CheckedAt);

    internal sealed class RunningJob(JobRunner owner, Guid id, string name, Recipe recipe, Func<string> chooseImage, CannedAnswer? canned = null) : IAsyncDisposable
    {
        /// <summary>The exit code after SIGKILL.</summary>
        private const int Killed = 137;

        private readonly string _container = Workspace.SandboxName(id);
        private string _image = string.Empty;
        private ContainerOutput? _output;
        private long _startedAt;
        private SandboxOutcome? _outcome;
        private bool _disposed;

        public async Task StartAsync(Stream archive, CancellationToken ct)
        {
            var workspace = owner._workspace;
            var credential = canned is null ? await ReadCredentialAsync(recipe, ct) : string.Empty;
            // A call to the engine is never given up halfway: what it creates after the cleanup would stay. The caller is asked between the calls.
            using var limited = new CancellationTokenSource(PrepareTimeout);
            var steady = limited.Token;
            _image = await workspace.FindImageAsync(chooseImage(), steady);
            string volume;
            try
            {
                await using var input = await InputArchive.RebuildAsync(archive, owner._options.MaxInputMb * 1024L * 1024, ct);
                volume = await workspace.CreateInputAsync(id, _image, input, steady);
            }
            catch (Exception exception) when (exception is InvalidDataException or EndOfStreamException or FormatException)
            {
                throw new JobRefusedException(Refusal.InvalidInput, exception is InvalidDataException ? exception.Message : "The archive is damaged.");
            }

            ct.ThrowIfCancellationRequested();
            string? network = null;
            var token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
            if (recipe.Provider is { } provider)
            {
                network = await workspace.CreateNetworkAsync(id, steady);
                await workspace.StartGatewayAsync(id, network,
                    new GatewaySettings(provider.Url!, provider.Paths, provider.Header, credential!, provider.Private, token, recipe.TimeoutSeconds + 60, canned, provider.SingleCall), steady);
                ct.ThrowIfCancellationRequested();
            }

            var environment = recipe.Environment.ToDictionary(static item => item.Key, item => item.Value
                .Replace("{gateway}", $"http://{Gateway.Alias}:{Gateway.Port}", StringComparison.Ordinal).Replace("{token}", token, StringComparison.Ordinal));
            if (recipe.Api is not null)
            {
                environment[ModelQuestion.KeyVariable] = token;
                environment["DOTNET_EnableDiagnostics"] = "0";
            }

            await workspace.CreateSandboxAsync(id, _image, recipe, environment, volume, network, steady);
            ct.ThrowIfCancellationRequested();
            _output = await owner._docker.AttachAsync(_container, steady);
            _startedAt = Stopwatch.GetTimestamp();
            await owner._docker.PostAsync($"containers/{_container}/start", null, steady);
        }

        /// <summary>The last event comes after everything of the job is removed.</summary>
        public async IAsyncEnumerable<SandboxEvent> ReadAsync([EnumeratorCancellation] CancellationToken ct)
        {
            yield return new SandboxEvent.Started(_image);

            using var limited = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var left = TimeSpan.FromSeconds(recipe.TimeoutSeconds) - Stopwatch.GetElapsedTime(_startedAt);
            limited.CancelAfter(left > TimeSpan.Zero ? left : TimeSpan.Zero);
            await using var lines = _output!.ReadLinesAsync(recipe.OutputMb * 1024L * 1024, limited.Token).GetAsyncEnumerator(limited.Token);
            SandboxEvent.Finished? finished = null;
            while (finished is null)
            {
                SandboxEvent? line = null;
                try
                {
                    if (await lines.MoveNextAsync())
                    {
                        line = lines.Current.IsError ? new SandboxEvent.Diagnostic(lines.Current.Line) : new SandboxEvent.Output(lines.Current.Line);
                    }
                    else
                    {
                        finished = await GetResultAsync(limited.Token);
                    }
                }
                catch (OutputLimitException)
                {
                    finished = new SandboxEvent.Finished(SandboxOutcome.TooMuchOutput);
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    finished = new SandboxEvent.Finished(SandboxOutcome.TimedOut);
                }
                catch (Exception exception) when (exception is DockerException or IOException)
                {
                    owner.LogEngineFailed(exception);
                    finished = new SandboxEvent.Finished(SandboxOutcome.Lost);
                }

                if (line is not null)
                {
                    yield return line;
                }
            }

            _outcome = finished.Outcome;
            await DisposeAsync();
            yield return finished;
        }

        public async ValueTask DisposeAsync()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _output?.Dispose();
            await owner.RemoveAsync(id);
            owner._active.TryRemove(id, out _);
            owner._slots.Release();
            if (_startedAt != 0)
            {
                owner.LogEnded(id, _outcome);
                // The span of the request lasts as long as the job.
                var outcome = JsonNamingPolicy.SnakeCaseLower.ConvertName(_outcome?.ToString() ?? "Cancelled");
                Activity.Current?.SetTag("auditmesh.job.id", id).SetTag("auditmesh.recipe", name).SetTag("auditmesh.outcome", outcome);
                Jobs.Record(Stopwatch.GetElapsedTime(_startedAt).TotalSeconds, new("recipe", name), new("outcome", outcome));
            }
        }

        /// <summary>The program can close its output and go on, so the end of the output is not the end of the job.</summary>
        private async Task<SandboxEvent.Finished> GetResultAsync(CancellationToken ct)
        {
            var exitCode = await owner._docker.WaitAsync(_container, ct);
            // The engine learns the reason of a kill from another event, which can come after the end of the container.
            for (var attempt = 0; exitCode == Killed && attempt < 10; attempt++)
            {
                if (await owner._workspace.IsOutOfMemoryAsync(_container, ct))
                {
                    return new SandboxEvent.Finished(SandboxOutcome.OutOfMemory);
                }

                await Task.Delay(TimeSpan.FromMilliseconds(200), ct);
            }

            return await owner._workspace.IsOutOfMemoryAsync(_container, ct) ? new SandboxEvent.Finished(SandboxOutcome.OutOfMemory) : new SandboxEvent.Finished(SandboxOutcome.Exited, exitCode);
        }
    }
}
