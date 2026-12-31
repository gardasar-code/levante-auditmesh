using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;

namespace Levante.AuditMesh.LoadTest;

/// <summary>A real process of the installation, as it is delivered, with the command "worker".</summary>
internal sealed class WorkerHost : IAsyncDisposable
{
    private readonly Process _process;
    private readonly StringBuilder _log = new();
    private readonly Uri _url;

    private WorkerHost(string connection, IReadOnlyDictionary<string, string> settings)
    {
        _url = FindUrl();
        var start = new ProcessStartInfo("dotnet", [typeof(Program).Assembly.Location, "worker"])
        {
            WorkingDirectory = Path.GetTempPath(),
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        start.Environment["ASPNETCORE_ENVIRONMENT"] = "Production";
        start.Environment["ASPNETCORE_URLS"] = _url.ToString();
        start.Environment["ConnectionStrings__auditmesh"] = connection;
        foreach (var (name, value) in settings)
        {
            start.Environment[name] = value;
        }

        _process = Process.Start(start)!;
        _process.OutputDataReceived += Write;
        _process.ErrorDataReceived += Write;
        _process.BeginOutputReadLine();
        _process.BeginErrorReadLine();

        void Write(object sender, DataReceivedEventArgs line)
        {
            lock (_log)
            {
                _log.AppendLine(line.Data);
            }
        }
    }

    public string Name => $"{Environment.MachineName}/{_process.Id}";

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

    public static WorkerHost Start(string connection, IReadOnlyDictionary<string, string> settings) => new(connection, settings);

    /// <summary>Whether the process says that it may take work.</summary>
    public async Task<bool> IsReadyAsync(CancellationToken ct)
    {
        using var http = new HttpClient { BaseAddress = _url, Timeout = TimeSpan.FromSeconds(10) };
        try
        {
            using var response = await http.GetAsync("/health/ready", ct);
            return response.IsSuccessStatusCode;
        }
        catch (HttpRequestException)
        {
            return false;
        }
    }

    public async Task<HttpStatusCode> GetAsync(string path, string? token, CancellationToken ct)
    {
        using var http = new HttpClient { BaseAddress = _url };
        http.DefaultRequestHeaders.Authorization = token is null ? null : new AuthenticationHeaderValue("Bearer", token);
        using var response = await http.GetAsync(path, ct);
        return response.StatusCode;
    }

    public async Task WaitAsync(CancellationToken ct)
    {
        var started = Stopwatch.GetTimestamp();
        while (!await IsReadyAsync(ct))
        {
            if (_process.HasExited || Stopwatch.GetElapsedTime(started) > TimeSpan.FromSeconds(60))
            {
                throw new InvalidOperationException($"The worker is not ready:\n{Log}");
            }

            await Task.Delay(100, ct);
        }
    }

    /// <summary>The process ends at once, like after a crash of the machine.</summary>
    public async Task KillAsync(CancellationToken ct)
    {
        _process.Kill(entireProcessTree: true);
        await _process.WaitForExitAsync(ct);
    }

    public async ValueTask DisposeAsync()
    {
        if (!_process.HasExited)
        {
            await KillAsync(CancellationToken.None);
        }

        _process.Dispose();
    }

    private static Uri FindUrl()
    {
        // The port is free again when the listener stops. The process takes it at once.
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return new Uri($"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}");
    }
}
