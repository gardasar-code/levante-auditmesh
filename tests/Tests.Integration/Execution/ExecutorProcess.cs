using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using Levante.AuditMesh.Infrastructure.Execution;
using Levante.AuditMesh.Sandbox;

namespace Levante.AuditMesh.Tests.Integration.Execution;

/// <summary>The image is built once for all tests that need it.</summary>
[CollectionDefinition]
public sealed class ExecutorCollection : ICollectionFixture<ExecutorImage>;

/// <summary>The image of the executor, built from the code under test.</summary>
public sealed class ExecutorImage : IAsyncLifetime
{
    /// <summary>A shell and the usual tools: what an attacker inside a sandbox would like to have.</summary>
    public const string Shell = "alpine:3.23@sha256:469c9ea410b9215eaee7976ba6c0639039b444be8e5d638f7abbada189971eb2";

    public static string Root { get; } = FindRoot();

    public string Executor { get; private set; } = string.Empty;

    public string Alpine { get; private set; } = string.Empty;

    /// <summary>The address of the machine as a container sees it.</summary>
    public string MachineAddress { get; private set; } = string.Empty;

    public static async Task<string> DockerAsync(CancellationToken ct, params string[] arguments) => (await Command.RunAsync("docker", Root, ct, arguments)).Succeeded().Trim();

    public async ValueTask InitializeAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        const string Tag = "tests";
        (await Command.RunAsync("dotnet", Root, ct, "publish", "src/AuditMesh.Executor", "-c", "Release", "--no-build", "-t:PublishContainer", $"-p:ContainerImageTag={Tag}")).Succeeded();
        await DockerAsync(ct, "pull", "--quiet", Shell);
        Executor = await DockerAsync(ct, "image", "inspect", $"levante-auditmesh-executor:{Tag}", "--format", "{{.Id}}");
        Alpine = await DockerAsync(ct, "image", "inspect", Shell, "--format", "{{.Id}}");
        MachineAddress = await DockerAsync(ct, "network", "inspect", "bridge", "--format", "{{(index .IPAM.Config 0).Gateway}}");
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private static string FindRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(directory.FullName, "Levante.AuditMesh.slnx")))
        {
            directory = directory.Parent ?? throw new InvalidOperationException("The solution was not found.");
        }

        return directory.FullName;
    }
}

/// <summary>A real executor in its own process, as an installation runs it. The recipes are the ones of its operator: the test.</summary>
internal sealed class ExecutorProcess : IAsyncDisposable
{
    private readonly TemporaryDirectory _directory = new();
    private readonly Process _process;
    private readonly StringBuilder _log = new();
    private readonly string _token;

    private ExecutorProcess(string image, string installation, IReadOnlyDictionary<string, string> settings, ExecutorProcess? previous)
    {
        Installation = installation;
        _token = previous?._token ?? Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
        Url = previous?.Url ?? FindUrl();

        File.WriteAllText(_directory.Combine("token"), _token);
        var start = new ProcessStartInfo("dotnet", [Path.Combine(ExecutorImage.Root, "src/AuditMesh.Executor/bin/Release/net11.0/Levante.AuditMesh.Executor.dll")])
        {
            WorkingDirectory = _directory.Path,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        start.Environment["ASPNETCORE_ENVIRONMENT"] = "Production";
        start.Environment["ASPNETCORE_URLS"] = Url.ToString();
        start.Environment["Executor__Installation"] = installation;
        start.Environment["Executor__Image"] = image;
        start.Environment["Executor__TokenSha256"] = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(_token)));
        foreach (var (name, value) in settings)
        {
            start.Environment[$"Executor__{name.Replace(":", "__", StringComparison.Ordinal)}"] = value;
        }

        _process = Process.Start(start)!;
        _process.OutputDataReceived += Write;
        _process.ErrorDataReceived += Write;
        _process.BeginOutputReadLine();
        _process.BeginErrorReadLine();
        Options = new SandboxOptions { Url = Url, TokenFile = _directory.Combine("token") };
        Client = new SandboxClient(Options);

        void Write(object sender, DataReceivedEventArgs line)
        {
            lock (_log)
            {
                _log.AppendLine(line.Data);
            }
        }
    }

    public string Installation { get; }

    public Uri Url { get; }

    public string Token => _token;

    public SandboxOptions Options { get; }

    public SandboxClient Client { get; }

    public string Log
    {
        get
        {
            lock (_log)
            {
                return _log.ToString();
            }
        }
    }

    public static string NewInstallation() => $"test-{Guid.NewGuid():N}"[..20];

    /// <param name="image">Image of the executor.</param>
    /// <param name="settings">Settings without their prefix.</param>
    /// <param name="ct">Stops the start.</param>
    /// <param name="installation">Null: a new one.</param>
    /// <param name="ready">False: it is enough that the process answers.</param>
    /// <param name="previous">A stopped executor whose address and token are used again.</param>
    public static async Task<ExecutorProcess> StartAsync(
        string image, IReadOnlyDictionary<string, string> settings, CancellationToken ct, string? installation = null, bool ready = true, ExecutorProcess? previous = null)
    {
        var process = new ExecutorProcess(image, installation ?? NewInstallation(), settings, previous);
        try
        {
            await process.WaitAsync(ready ? "/health/ready" : "/health/live", ct);
            return process;
        }
        catch
        {
            await process.DisposeAsync();
            throw;
        }
    }

    public async Task<(List<string> Output, List<string> Errors, SandboxEvent.Finished Result)> RunAsync(string recipe, CancellationToken ct, params InputFile[] files)
    {
        var output = new List<string>();
        var errors = new List<string>();
        await foreach (var item in Client.RunAsync(Guid.NewGuid(), recipe, files, ct))
        {
            switch (item)
            {
                case SandboxEvent.Output line:
                    output.Add(line.Line);
                    break;
                case SandboxEvent.Diagnostic line:
                    errors.Add(line.Line);
                    break;
                case SandboxEvent.Finished finished:
                    return (output, errors, finished);
            }
        }

        throw new InvalidOperationException("The job has no end.");
    }

    /// <summary>Containers, networks and volumes of jobs that exist now.</summary>
    public async Task<string> LeftoversAsync(CancellationToken ct)
    {
        string[] filter = ["--filter", $"label=auditmesh.installation={Installation}", "--filter", "label=auditmesh.job"];
        return string.Join('\n', ((string[])[
            await ExecutorImage.DockerAsync(ct, ["ps", "--all", "--quiet", .. filter]),
            await ExecutorImage.DockerAsync(ct, ["network", "ls", "--quiet", .. filter]),
            await ExecutorImage.DockerAsync(ct, ["volume", "ls", "--quiet", .. filter])]).Where(static text => text.Length > 0));
    }

    /// <summary>The process ends at once, like after a crash.</summary>
    public async Task KillAsync(CancellationToken ct)
    {
        _process.Kill(entireProcessTree: true);
        await _process.WaitForExitAsync(ct);
    }

    /// <summary>The usual stop of a service.</summary>
    public async Task StopAsync(CancellationToken ct)
    {
        await Command.RunAsync("kill", _directory.Path, ct, "-TERM", _process.Id.ToString(System.Globalization.CultureInfo.InvariantCulture));
        await _process.WaitForExitAsync(ct);
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        if (!_process.HasExited)
        {
            await StopAsync(CancellationToken.None);
        }

        _process.Dispose();
        // The networks of the installation, and everything a killed executor could not remove.
        foreach (var (kind, all) in ((string, string)[])[("container", "--all"), ("network", "--no-trunc")])
        {
            var found = await ExecutorImage.DockerAsync(CancellationToken.None, kind, "ls", "--quiet", all, "--filter", $"label=auditmesh.installation={Installation}");
            if (found.Length > 0)
            {
                await ExecutorImage.DockerAsync(CancellationToken.None, [kind, "rm", "--force", .. found.Split('\n')]);
            }
        }

        _directory.Dispose();
    }

    private static Uri FindUrl()
    {
        // The port is free again when the listener stops. The executor takes it at once.
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return new Uri($"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}");
    }

    private async Task WaitAsync(string path, CancellationToken ct)
    {
        using var http = new HttpClient { BaseAddress = Url };
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(30));
        while (!_process.HasExited)
        {
            try
            {
                using var response = await http.GetAsync(path, limit.Token);
                if (response.IsSuccessStatusCode)
                {
                    return;
                }

                await Task.Delay(200, limit.Token);
            }
            catch (HttpRequestException)
            {
                await Task.Delay(200, limit.Token);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                break;
            }
        }

        throw new InvalidOperationException($"The executor is not ready:\n{Log}");
    }
}
