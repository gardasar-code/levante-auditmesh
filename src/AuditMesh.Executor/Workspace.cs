using System.Net;
using System.Text.Json;
using Levante.AuditMesh.Sandbox;

namespace Levante.AuditMesh.Executor;

/// <summary>Containers, networks and volumes of jobs. Everything has the labels of the installation and of the job, so it can be found after a crash.</summary>
internal sealed class Workspace(DockerEngine docker, ExecutorOptions options)
{
    private const string InstallationLabel = "auditmesh.installation";
    private const string JobLabel = "auditmesh.job";
    private const string RuntimeLabel = "auditmesh.runtime";
    private const string InputDirectory = "/input";
    private const string ProgramDirectory = "/usr/local/bin";
    private const string User = "65532:65532";
    private const string IsolatedGateway = "com.docker.network.bridge.gateway_mode_ipv4";
    private const string IsolatedGateway6 = "com.docker.network.bridge.gateway_mode_ipv6";
    private const string ContainersTalk = "com.docker.network.bridge.enable_icc";

    /// <summary>The loader never starts, but the engine wants a command.</summary>
    private static readonly string[] Nothing = ["-"];

    private readonly string _outside = $"auditmesh-{options.Installation}-egress";

    public static string SandboxName(Guid job) => $"auditmesh-{job:N}-sandbox";

    public static string GatewayName(Guid job) => $"auditmesh-{job:N}-gateway";

    /// <summary>What the engine says about itself. <see cref="IsolationCheck"/> looks at the rest.</summary>
    public async Task<string> CheckEngineAsync(CancellationToken ct)
    {
        var info = await docker.GetAsync("info", ct);
        var security = info.GetProperty("SecurityOptions").EnumerateArray().Select(static item => item.GetString() ?? string.Empty).ToList();
        if (info.GetProperty("OSType").GetString() != "linux" || info.GetProperty("CgroupVersion").GetString() != "2")
        {
            throw new JobRefusedException(Refusal.Unavailable, "The container engine has to run Linux containers with cgroup version 2.");
        }

        if (!security.Exists(static item => item.StartsWith("name=seccomp", StringComparison.Ordinal) && !item.Contains("unconfined", StringComparison.Ordinal)))
        {
            throw new JobRefusedException(Refusal.Unavailable, "The container engine does not filter system calls.");
        }

        return $"{info.GetProperty("ID").GetString()} {info.GetProperty("ServerVersion").GetString()}";
    }

    /// <summary>Returns the digest of an image that is already on the machine. Nothing is downloaded for a job.</summary>
    public async Task<string> FindImageAsync(string reference, CancellationToken ct)
    {
        try
        {
            var image = await docker.GetAsync($"images/{reference}/json", ct);
            // Such a directory would be an anonymous volume: writable and without a limit.
            if (image.GetProperty("Config").TryGetProperty("Volumes", out var volumes) && volumes.ValueKind == JsonValueKind.Object && volumes.EnumerateObject().Any())
            {
                throw new JobRefusedException(Refusal.Unavailable, "The image declares volumes and cannot be used.");
            }

            return image.GetProperty("Id").GetString()!;
        }
        catch (DockerException exception) when (exception.Status == HttpStatusCode.NotFound)
        {
            throw new JobRefusedException(Refusal.Unavailable, "The image of the recipe is not on the machine. Pull it first.");
        }
    }

    /// <summary>Fills a volume through a container that never starts. The sandbox gets the volume read-only.</summary>
    public async Task<string> CreateInputAsync(Guid job, string image, Stream archive, CancellationToken ct)
    {
        var volume = $"auditmesh-{job:N}-input";
        await docker.PostAsync("volumes/create", new { Name = volume, Labels = Labels(job) }, ct);
        var loader = $"auditmesh-{job:N}-loader";
        await CreateContainerAsync(loader, new
        {
            Image = image,
            Entrypoint = Nothing,
            Labels = Labels(job),
            HostConfig = new { NetworkMode = "none", Mounts = new[] { Input(volume, readOnly: false) } },
        }, ct);
        await docker.UploadAsync(loader, InputDirectory, archive, ct);
        await docker.DeleteAsync($"containers/{loader}?force=1", ct);
        return volume;
    }

    /// <summary>The name of the processor in packages of npm.</summary>
    public async Task<string> FindArchitectureAsync(CancellationToken ct) => (await docker.GetAsync("version", ct)).GetProperty("Arch").GetString() switch
    {
        "amd64" => "x64",
        "arm64" => "arm64",
        _ => throw new UpdateException("There is no package for this processor."),
    };

    /// <summary>Puts a program into a copy of an image. Nothing of either is started.</summary>
    public async Task<string> BuildImageAsync(Guid job, string image, string recipe, string version, Stream archive, CancellationToken ct)
    {
        var builder = $"auditmesh-{job:N}-builder";
        await CreateContainerAsync(builder, new { Image = image, Labels = Labels(job), HostConfig = new { NetworkMode = "none" } }, ct);
        await docker.UploadAsync(builder, ProgramDirectory, archive, ct);
        var labels = new Dictionary<string, string> { [InstallationLabel] = options.Installation, [RuntimeLabel] = recipe };
        var created = await docker.PostAsync($"commit?container={builder}&repo=auditmesh-runtime-{options.Installation}-{recipe}&tag={version}", new { Labels = labels }, ct, DockerEngine.LongCall);
        await docker.DeleteAsync($"containers/{builder}?force=1", ct);
        return created.GetProperty("Id").GetString()!;
    }

    /// <summary>Only images made by <see cref="BuildImageAsync"/>. One that is running stays until the next time.</summary>
    public async Task RemoveImagesAsync(Predicate<string> selected, CancellationToken ct)
    {
        var filters = Uri.EscapeDataString(JsonSerializer.Serialize(new { label = new[] { $"{InstallationLabel}={options.Installation}", RuntimeLabel } }));
        foreach (var id in (await docker.GetAsync($"images/json?all=1&filters={filters}", ct)).EnumerateArray().Select(static item => item.GetProperty("Id").GetString()!).Where(id => selected(id)))
        {
            try
            {
                // Without the option the engine also removes the image of the settings when it has no tag.
                await docker.DeleteAsync($"images/{id}?noprune=1", ct);
            }
            catch (DockerException exception) when (exception.Status == HttpStatusCode.Conflict)
            {
            }
        }
    }

    /// <summary>A network with nothing on it but the sandbox and its gateway: no way out, no address of the machine.</summary>
    public async Task<string> CreateNetworkAsync(Guid job, CancellationToken ct)
    {
        var name = $"auditmesh-{job:N}";
        await docker.PostAsync("networks/create", new
        {
            Name = name,
            Driver = "bridge",
            Internal = true,
            EnableIPv6 = false,
            Labels = Labels(job),
            Options = new Dictionary<string, string> { [IsolatedGateway] = "isolated", [IsolatedGateway6] = "isolated" },
        }, ct);
        var network = await docker.GetAsync($"networks/{name}", ct);
        if (!network.GetProperty("Internal").GetBoolean() || Option(network, IsolatedGateway) != "isolated")
        {
            throw new JobRefusedException(Refusal.Unavailable, "The container engine did not isolate the network.");
        }

        return name;
    }

    public async Task StartGatewayAsync(Guid job, string network, GatewaySettings settings, CancellationToken ct)
    {
        var networks = new Dictionary<string, object> { [network] = new { Aliases = new[] { Gateway.Alias } } };
        // A rehearsal has no way out at all.
        if (settings.Canned is null)
        {
            await EnsureOutsideAsync(ct);
            networks = new Dictionary<string, object> { [_outside] = new { }, [network] = networks[network] };
        }

        var name = GatewayName(job);
        var limits = new Recipe { MemoryMb = 256, ScratchMb = 16, Processes = 128 };
        var environment = new Dictionary<string, string>
        {
            [Gateway.Variable] = JsonSerializer.Serialize(settings, SandboxJson.Options),
            ["DOTNET_EnableDiagnostics"] = "0",
        };
        await CreateContainerAsync(name, Isolated(job, options.Image, null, ["gateway"], environment, limits, null, networks), ct);
        using var output = await docker.AttachAsync(name, ct);
        await docker.PostAsync($"containers/{name}/start", null, ct);
        using var limited = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limited.CancelAfter(TimeSpan.FromSeconds(30));
        try
        {
            await foreach (var (_, line) in output.ReadLinesAsync(64 * 1024, limited.Token))
            {
                if (line == Gateway.ReadyLine)
                {
                    return;
                }
            }
        }
        catch (Exception exception) when (exception is OutputLimitException || (exception is OperationCanceledException && !ct.IsCancellationRequested))
        {
            // The same answer as for a gateway that stopped.
        }

        throw new JobRefusedException(Refusal.Unavailable, "The gateway to the provider did not start.");
    }

    /// <summary>Everything a sandbox may have is in <see cref="Isolated"/>. The container is not started yet.</summary>
    public Task CreateSandboxAsync(Guid job, string image, Recipe recipe, IReadOnlyDictionary<string, string> environment, string volume, string? network, CancellationToken ct) =>
        // Without a command the entry point of the own image is used, as for the gateway.
        CreateContainerAsync(SandboxName(job), Isolated(job, image, recipe.Api is null ? recipe.Command[..1] : null, recipe.Api is null ? recipe.Command[1..] : [ModelQuestion.Command, recipe.Provider!.Paths[0]], environment, recipe, volume,
            network is null ? null : new Dictionary<string, object> { [network] = new { } }), ct);

    /// <summary>The check uses the entry point of the own image and otherwise the same container as a job.</summary>
    public Task CreateCheckAsync(Guid job, string volume, string network, CancellationToken ct) =>
        CreateContainerAsync(SandboxName(job), Isolated(job, options.Image, null, ["check"], new Dictionary<string, string> { ["DOTNET_EnableDiagnostics"] = "0" },
            new Recipe { MemoryMb = 256, ScratchMb = 16 }, volume, new Dictionary<string, object> { [network] = new { } }), ct);

    public async Task<bool> IsOutOfMemoryAsync(string container, CancellationToken ct) =>
        (await docker.GetAsync($"containers/{container}/json", ct)).GetProperty("State").GetProperty("OOMKilled").GetBoolean();

    /// <summary>Removes everything of one job, whether it was finished or not.</summary>
    public Task RemoveAsync(Guid job, CancellationToken ct) => RemoveAsync(id => id == job.ToString("N"), $"{JobLabel}={job:N}", ct);

    /// <summary>Removes what belongs to jobs that are not known: a crash of the executor leaves them.</summary>
    public Task RemoveOrphansAsync(Func<Guid, bool> isActive, CancellationToken ct) =>
        RemoveAsync(id => !(Guid.TryParseExact(id, "N", out var job) && isActive(job)), JobLabel, ct);

    private async Task RemoveAsync(Func<string, bool> selected, string label, CancellationToken ct)
    {
        var filters = Uri.EscapeDataString(JsonSerializer.Serialize(new { label = new[] { $"{InstallationLabel}={options.Installation}", label } }));
        // A volume or a network cannot be removed while a container uses it.
        foreach (var id in Selected(await docker.GetAsync($"containers/json?all=1&filters={filters}", ct), "Id"))
        {
            await docker.DeleteAsync($"containers/{id}?force=1&v=1", ct);
        }

        foreach (var id in Selected(await docker.GetAsync($"networks?filters={filters}", ct), "Id"))
        {
            await docker.DeleteAsync($"networks/{id}", ct);
        }

        foreach (var id in Selected((await docker.GetAsync($"volumes?filters={filters}", ct)).GetProperty("Volumes"), "Name"))
        {
            await docker.DeleteAsync($"volumes/{id}?force=1", ct);
        }

        IEnumerable<string> Selected(JsonElement items, string key) => items.ValueKind != JsonValueKind.Array ? [] :
            [.. items.EnumerateArray().Where(item => selected(item.GetProperty("Labels").GetProperty(JobLabel).GetString() ?? string.Empty)).Select(item => item.GetProperty(key).GetString()!)];
    }

    /// <summary>The network the gateways use to reach the providers. They cannot reach each other.</summary>
    private async Task EnsureOutsideAsync(CancellationToken ct)
    {
        JsonElement network;
        try
        {
            network = await docker.GetAsync($"networks/{_outside}", ct);
        }
        catch (DockerException exception) when (exception.Status == HttpStatusCode.NotFound)
        {
            try
            {
                await docker.PostAsync("networks/create", new
                {
                    Name = _outside,
                    Driver = "bridge",
                    Labels = new Dictionary<string, string> { [InstallationLabel] = options.Installation },
                    Options = new Dictionary<string, string> { [ContainersTalk] = "false" },
                }, ct);
            }
            catch (DockerException conflict) when (conflict.Status == HttpStatusCode.Conflict)
            {
                // Another job was faster.
            }

            network = await docker.GetAsync($"networks/{_outside}", ct);
        }

        if (Option(network, ContainersTalk) != "false")
        {
            throw new JobRefusedException(Refusal.Unavailable, $"The network {_outside} was changed. Remove it.");
        }
    }

    private object Isolated(Guid job, string image, string[]? entrypoint, string[] command, IReadOnlyDictionary<string, string> environment, Recipe limits,
        string? volume, Dictionary<string, object>? networks) => new
        {
            Image = image,
            Entrypoint = entrypoint,
            Cmd = command,
            User,
            WorkingDir = "/tmp",
            Env = environment.Select(static item => $"{item.Key}={item.Value}").Prepend("HOME=/tmp"),
            Labels = Labels(job),
            Healthcheck = new { Test = new[] { "NONE" } },
            AttachStdout = true,
            AttachStderr = true,
            HostConfig = new
            {
                NetworkMode = networks?.Keys.First() ?? "none",
                ReadonlyRootfs = true,
                Privileged = false,
                CapDrop = new[] { "ALL" },
                SecurityOpt = new[] { "no-new-privileges:true" },
                Runtime = string.IsNullOrEmpty(options.Runtime) ? null : options.Runtime,
                Init = true,
                IpcMode = "private",
                Memory = limits.MemoryMb * 1024L * 1024,
                // The same value: no swap.
                MemorySwap = limits.MemoryMb * 1024L * 1024,
                NanoCpus = (long)(limits.Cpus * 1_000_000_000),
                PidsLimit = limits.Processes,
                Ulimits = new[] { new { Name = "nofile", Soft = 4096, Hard = 4096 }, new { Name = "core", Soft = 0, Hard = 0 } },
                Tmpfs = new Dictionary<string, string> { ["/tmp"] = $"rw,noexec,nosuid,nodev,size={limits.ScratchMb}m,mode=1777" },
                Mounts = volume is null ? [] : new[] { Input(volume, readOnly: true) },
                // Output of an agent holds source code. The engine must not keep it.
                LogConfig = new { Type = "none" },
                RestartPolicy = new { Name = "no" },
            },
            NetworkingConfig = new { EndpointsConfig = networks ?? [] },
        };

    private async Task CreateContainerAsync(string name, object body, CancellationToken ct)
    {
        var created = await docker.PostAsync($"containers/create?name={name}", body, ct);
        // The engine warns here when it drops a limit.
        if (created.TryGetProperty("Warnings", out var warnings) && warnings.ValueKind == JsonValueKind.Array && warnings.GetArrayLength() > 0)
        {
            throw new JobRefusedException(Refusal.Unavailable, $"The container engine cannot isolate the job: {warnings}");
        }
    }

    private Dictionary<string, string> Labels(Guid job) => new() { [InstallationLabel] = options.Installation, [JobLabel] = job.ToString("N") };

    private static object Input(string volume, bool readOnly) =>
        new { Type = "volume", Source = volume, Target = InputDirectory, ReadOnly = readOnly, VolumeOptions = new { NoCopy = true } };

    private static string? Option(JsonElement network, string name) =>
        network.GetProperty("Options") is { ValueKind: JsonValueKind.Object } values && values.TryGetProperty(name, out var value) ? value.GetString() : null;
}

internal enum Refusal
{
    UnknownRecipe,
    InvalidInput,
    Duplicate,
    Busy,

    /// <summary>The executor is starting, or the engine does not answer.</summary>
    Later,

    /// <summary>The isolation, the image or the credential is missing. There is no other way to run the job.</summary>
    Unavailable,
}

internal sealed class JobRefusedException(Refusal refusal, string message) : Exception(message)
{
    public Refusal Refusal { get; } = refusal;
}
