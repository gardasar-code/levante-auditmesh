using System.Text.Json;
using Levante.AuditMesh.Sandbox;

namespace Levante.AuditMesh.Executor;

/// <param name="Image">Digest of the image.</param>
/// <param name="Version">Version of the program. Null: not known yet.</param>
/// <param name="Integrity">Hash of the package. Null for the image of the settings.</param>
/// <param name="At">When it was activated.</param>
internal sealed record InstalledRuntime(string Image, string? Version, string? Integrity, DateTimeOffset At);

/// <param name="Image">The image the series began with.</param>
/// <param name="UsedAt">Its last job.</param>
internal sealed record SeriesImage(string Image, DateTimeOffset UsedAt);

/// <summary>What is known about the program of one recipe.</summary>
internal sealed record RecipeRuntime
{
    /// <summary>The image of the settings when this was written.</summary>
    public required string Base { get; init; }

    public required InstalledRuntime Active { get; init; }

    /// <summary>The last one that worked before.</summary>
    public InstalledRuntime? Previous { get; init; }

    /// <summary>The version that is being installed. It stays after a crash.</summary>
    public string? Attempt { get; init; }

    /// <summary>Versions that did not pass or were taken back. Only an operator can ask for them again.</summary>
    public IReadOnlyList<string> Rejected { get; init; } = [];

    /// <summary>Jobs that belong together keep the image of their first one.</summary>
    public IReadOnlyDictionary<Guid, SeriesImage> Series { get; init; } = new Dictionary<Guid, SeriesImage>();

    /// <summary>The newest first.</summary>
    public IReadOnlyList<RuntimeEvent> Events { get; init; } = [];

    /// <summary>Everything that may still be started.</summary>
    public IEnumerable<string> Images => Series.Values.Select(static item => item.Image).Append(Active.Image).Append(Previous?.Image).Append(Base).OfType<string>().Distinct();

    public RecipeRuntime With(RuntimeEvent item) => this with { Events = [item, .. Events.Take(MaxEvents - 1)] };

    private const int MaxEvents = 20;
}

/// <summary>
/// Which image a recipe uses, in one file. The file is replaced as a whole, so a crash leaves either the old state or the new one, and
/// a switch to another version is one step.
/// </summary>
internal sealed class RuntimeStore(ExecutorOptions options, TimeProvider time)
{
    private const string FileName = "runtimes.json";

    private static readonly TimeSpan SeriesLifetime = TimeSpan.FromDays(14);

    private readonly Lock _lock = new();
    private Dictionary<string, RecipeRuntime>? _recipes;

    /// <summary>For files of an update. Its content is removed at the start.</summary>
    public string Staging => Path.Combine(options.StateDirectory, "staging");

    /// <summary>Null: the recipe has no updates and always uses the image of the settings.</summary>
    public RecipeRuntime? Find(string recipe)
    {
        lock (_lock)
        {
            return Read(recipe);
        }
    }

    /// <summary>The image for a job.</summary>
    /// <param name="recipe">Name of the recipe.</param>
    /// <param name="series">Jobs with the same value use the same image, also when another one was activated in the meantime.</param>
    public string Choose(string recipe, Guid? series)
    {
        lock (_lock)
        {
            if (Read(recipe) is not { } state)
            {
                return options.Recipes[recipe].Image;
            }

            if (series is not { } id)
            {
                return state.Active.Image;
            }

            var now = time.GetUtcNow();
            var known = state.Series.GetValueOrDefault(id);
            var image = known?.Image ?? state.Active.Image;
            // Not written for every job: only the day matters.
            if (known is null || now - known.UsedAt > TimeSpan.FromDays(1))
            {
                Write(recipe, state with
                {
                    Series = state.Series.Where(item => item.Key != id && now - item.Value.UsedAt < SeriesLifetime).Append(new(id, new SeriesImage(image, now))).ToDictionary(),
                });
            }

            return image;
        }
    }

    public RecipeRuntime Change(string recipe, Func<RecipeRuntime, RecipeRuntime> change)
    {
        lock (_lock)
        {
            var changed = change(Read(recipe) ?? throw new InvalidOperationException("The recipe has no updates."));
            Write(recipe, changed);
            return changed;
        }
    }

    public RuntimeEvent Event(RuntimeEventKind kind, string? version, string? detail = null) => new(time.GetUtcNow(), kind, version, detail);

    private RecipeRuntime? Read(string recipe)
    {
        if (options.Recipes[recipe] is not { Updates: not null, Image: var image })
        {
            return null;
        }

        _recipes ??= Load();
        // Another image in the settings is a decision of the operator and begins a new history of versions.
        if (_recipes.GetValueOrDefault(recipe) is not { } state || state.Base != image)
        {
            state = new RecipeRuntime { Base = image, Active = new InstalledRuntime(image, null, null, time.GetUtcNow()), Events = _recipes.GetValueOrDefault(recipe)?.Events ?? [] };
        }

        return state;
    }

    private Dictionary<string, RecipeRuntime> Load()
    {
        var file = Path.Combine(options.StateDirectory, FileName);
        return File.Exists(file) ? JsonSerializer.Deserialize<Dictionary<string, RecipeRuntime>>(File.ReadAllBytes(file), SandboxJson.Options) ?? [] : [];
    }

    private void Write(string recipe, RecipeRuntime state)
    {
        var changed = new Dictionary<string, RecipeRuntime>(_recipes ??= Load()) { [recipe] = state };
        var file = Path.Combine(options.StateDirectory, FileName);
        var next = $"{file}.next";
        using (var stream = new FileStream(next, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(stream, changed, SandboxJson.Options);
            stream.Flush(flushToDisk: true);
        }

        File.Move(next, file, overwrite: true);
        _recipes = changed;
    }
}
