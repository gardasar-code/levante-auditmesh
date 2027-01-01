using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Levante.AuditMesh.Tests.Fixtures;

namespace Levante.AuditMesh.Tests.Deployment;

internal sealed record CommandResult(int ExitCode, string Output)
{
    public string Succeeded()
    {
        Assert.True(ExitCode == 0, Output);
        return Output;
    }
}

/// <summary>A directory as an operator has it: the files of <c>deploy/</c>, prepared by <c>init.sh</c>.</summary>
internal sealed partial class Installation : IAsyncDisposable
{
    public const string Runs = "/api/v1/workspaces/main/runs";

    private static readonly string[] Final = ["succeeded", "partial", "failed", "cancelled"];

    private readonly int _portalPort = FreePort();
    private readonly int _apiPort = FreePort();

    private Installation(string name) => Name = name;

    public static string Root { get; } = FindRoot();

    public string Name { get; }

    public string Directory { get; } = System.IO.Directory.CreateTempSubdirectory("auditmesh-deployment-").FullName;

    public string Token { get; private set; } = string.Empty;

    public static Task<Installation> CreateAsync(string version, CancellationToken ct, params string[] options) => CreateAsync(version, Images.Release, ct, options);

    /// <param name="version">Version of the images.</param>
    /// <param name="release">Directory of the release with the files. Null: the files of this source.</param>
    /// <param name="ct">Cancellation.</param>
    /// <param name="options">For <c>init.sh</c>.</param>
    public static async Task<Installation> CreateAsync(string version, string? release, CancellationToken ct, params string[] options)
    {
        var installation = new Installation($"amtest-{Guid.NewGuid():N}"[..15]);
        await Images.UnpackAsync(installation.Directory, release, ct);
        var output = (await installation.RunAsync("./init.sh", ct, [version, .. options])).Succeeded();
        installation.Token = TokenLine().Match(output).Groups[1].Value;
        await installation.SetAsync(ct,
            ("AUDITMESH_PROJECT", installation.Name),
            ("AUDITMESH_PORTAL_ADDRESS", $"127.0.0.1:{installation._portalPort}"),
            ("AUDITMESH_API_ADDRESS", $"127.0.0.1:{installation._apiPort}"));
        await SyntheticRepository.CreateAsync("orders-api", installation.Combine("sources/example"), ct);
        return installation;
    }

    public string Combine(string name) => Path.Combine(Directory, name);

    /// <summary>The last line of a name wins.</summary>
    public Task SetAsync(CancellationToken ct, params (string Name, string Value)[] variables) =>
        File.AppendAllLinesAsync(Combine(".env"), variables.Select(static item => $"{item.Name}={item.Value}"), ct);

    public Task<CommandResult> ComposeAsync(CancellationToken ct, params string[] arguments) => RunAsync("docker", ct, ["compose", "--progress", "quiet", .. arguments]);

    public async Task StartAsync(CancellationToken ct)
    {
        var result = await ComposeAsync(ct, "up", "--detach", "--wait");
        if (result.ExitCode != 0)
        {
            Assert.Fail(result.Output + (await ComposeAsync(ct, "logs", "--no-color", "--tail", "40")).Output);
        }
    }

    public Task<CommandResult> RunAsync(string file, CancellationToken ct, params string[] arguments) => ExecuteAsync(file, Directory, ct, arguments);

    public static async Task<CommandResult> ExecuteAsync(string file, string directory, CancellationToken ct, params string[] arguments)
    {
        var start = new ProcessStartInfo(file.StartsWith("./", StringComparison.Ordinal) ? Path.Combine(directory, file[2..]) : file, arguments) { WorkingDirectory = directory, RedirectStandardOutput = true, RedirectStandardError = true };
        // Variables of the machine would win over the file of the installation.
        foreach (var name in start.Environment.Keys.Where(static key => key.StartsWith("AUDITMESH_", StringComparison.Ordinal) || key.StartsWith("COMPOSE_", StringComparison.Ordinal)).ToList())
        {
            start.Environment.Remove(name);
        }

        using var process = Process.Start(start)!;
        try
        {
            var error = process.StandardError.ReadToEndAsync(ct);
            var output = await process.StandardOutput.ReadToEndAsync(ct);
            await process.WaitForExitAsync(ct);
            return new CommandResult(process.ExitCode, output + await error);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw;
        }
    }

    public HttpClient CreateApiClient() => new()
    {
        BaseAddress = new Uri($"http://127.0.0.1:{_apiPort}"),
        DefaultRequestHeaders = { Authorization = new AuthenticationHeaderValue("Bearer", Token) },
    };

    /// <summary>The way of the browser: a session in a cookie and only the address of the portal.</summary>
    public async Task<HttpClient> SignInAsync(CancellationToken ct)
    {
        var client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{_portalPort}") };
        client.DefaultRequestHeaders.Add("Sec-Fetch-Site", "same-origin");
        using var response = await client.PostAsJsonAsync("/api/session", new { token = Token }, ct);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        return client;
    }

    /// <summary>A full audit with the fake agent, from the request to the end.</summary>
    public Task<string> AuditAsync(CancellationToken ct) => AuditAsync("full", ["example"], ct);

    public async Task<string> AuditAsync(string mode, string[] repositories, CancellationToken ct)
    {
        using var client = CreateApiClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, Runs)
        {
            Content = JsonContent.Create(new { mode, repositories }),
            Headers = { { "Idempotency-Key", Guid.NewGuid().ToString() } },
        };
        using var response = await client.SendAsync(request, ct);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var id = Text((await response.Content.ReadFromJsonAsync<JsonNode>(ct))!, "id");
        await FinishAsync(client, id, ct);
        return id;
    }

    public static async Task FinishAsync(HttpClient client, string id, CancellationToken ct)
    {
        while (true)
        {
            var run = (await ReadAsync(client, $"{Runs}/{id}", ct))["run"]!;
            if (Final.Contains(Text(run, "status")))
            {
                Assert.Equal("succeeded", Text(run, "status"));
                return;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(200), ct);
        }
    }

    public async Task<List<string>> RunIdsAsync(CancellationToken ct)
    {
        using var client = CreateApiClient();
        return [.. (await ReadAsync(client, Runs, ct))["items"]!.AsArray().Select(static item => Text(item!, "id"))];
    }

    public async Task<string> VersionAsync(CancellationToken ct)
    {
        using var client = CreateApiClient();
        return Text(await ReadAsync(client, "/api/v1/system", ct), "version");
    }

    public static async Task<JsonNode> ReadAsync(HttpClient client, string path, CancellationToken ct) => (await client.GetFromJsonAsync<JsonNode>(path, ct))!;

    public static string Text(JsonNode node, string name) => (string?)node[name] ?? throw new JsonException($"There is no {name}.");

    public async ValueTask DisposeAsync()
    {
        await ComposeAsync(CancellationToken.None, "--profile", "*", "down", "--volumes", "--timeout", "5");
        foreach (var file in new DirectoryInfo(Directory).EnumerateFiles("*", SearchOption.AllDirectories))
        {
            file.IsReadOnly = false;
        }

        System.IO.Directory.Delete(Directory, recursive: true);
    }

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private static string FindRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Levante.AuditMesh.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("The repository is not found.");
    }

    [GeneratedRegex("^  ([0-9a-f]{64})$", RegexOptions.Multiline)]
    private static partial Regex TokenLine();
}
