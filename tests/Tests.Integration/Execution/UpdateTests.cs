using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using Levante.AuditMesh.Application.Agents;
using Levante.AuditMesh.Infrastructure.Agents;
using Levante.AuditMesh.Sandbox;

namespace Levante.AuditMesh.Tests.Integration.Execution;

/// <summary>A real executor and engine, an invented registry and an invented program.</summary>
[Collection<ExecutorCollection>]
public sealed class UpdateTests(ExecutorImage image) : IAsyncLifetime
{
    private readonly TemporaryDirectory _directory = new();
    private readonly FakeRegistry _registry = new();
    private readonly string _installation = ExecutorProcess.NewInstallation();
    private string _image = string.Empty;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        await File.WriteAllTextAsync(_directory.Combine("credential"), "synthetic-agent-credential", Ct);
        Directory.CreateDirectory(_directory.Combine("state"));
        Directory.CreateDirectory(_directory.Combine("image"));
        File.Copy(Path.Combine(ExecutorImage.Root, "build", "agents", "codex", "run.sh"), _directory.Combine("image", "run.sh"));
        await File.WriteAllTextAsync(
            _directory.Combine("image", "Dockerfile"),
            $"FROM {ExecutorImage.Shell}\nCOPY --chmod=0555 codex /usr/local/bin/codex\nCOPY --chmod=0555 run.sh /usr/local/bin/run-agent\nUSER 65532:65532\nENTRYPOINT [\"run-agent\"]\n", Ct);
        await BuildAsync(FakeRegistry.Program("0.180.0"));
        await _registry.PublishAsync("0.181.0", FakeRegistry.Program("0.181.0"));
        await _registry.PublishAsync("0.182.0", FakeRegistry.Program("0.182.0"));
        _registry.SetLatest("0.181.0");
    }

    public async ValueTask DisposeAsync()
    {
        await _registry.DisposeAsync();
        foreach (var item in (await ImagesAsync(CancellationToken.None)).Append(_image))
        {
            await ExecutorImage.DockerAsync(CancellationToken.None, "image", "rm", "--force", item);
        }

        _directory.Dispose();
    }

    [Fact]
    public async Task Should_Use_The_New_Version_And_Keep_The_Old_One_For_A_Run_When_It_Starts()
    {
        var series = Guid.NewGuid();
        await using (var first = await StartAsync("Manual"))
        {
            var state = await WaitAsync(first, static state => state.Version is not null);
            Assert.Equal(("0.180.0", RuntimeEventKind.Measured), (state.Version, Assert.Single(state.Events).Kind));
            Assert.Equal("0.180.0", await RunAsync(first, series));
        }

        await using var executor = await StartAsync("OnStart");
        var updated = await WaitAsync(executor, static state => state.Version == "0.181.0");

        Assert.Equal(("0.180.0", RuntimeEventKind.Activated), (updated.Previous, updated.Events[0].Kind));
        Assert.StartsWith("sha512-", updated.Events[0].Detail, StringComparison.Ordinal);
        Assert.Equal(("0.180.0", "0.181.0"), (await RunAsync(executor, series), await RunAsync(executor, Guid.NewGuid())));
        Assert.Equal("0.181.0", (await new CodexProvider(executor.Client, TimeProvider.System).ProbeAsync(Ct)).Version);
        Assert.Empty(await executor.LeftoversAsync(Ct));
    }

    [Fact]
    public async Task Should_Not_Touch_A_Running_Job_And_Go_Back_When_Asked()
    {
        await using var executor = await StartAsync("Manual");
        await WaitAsync(executor, static state => state.Version is not null);
        var running = RunAsync(executor, Guid.NewGuid(), "wait");

        await executor.Client.UpdateAsync("codex", "0.181.0", Ct);
        await WaitAsync(executor, static state => state.Version == "0.181.0");
        Assert.False(running.IsCompleted);
        Assert.Equal("0.180.0", await running);

        var series = Guid.NewGuid();
        Assert.Equal("0.181.0", await RunAsync(executor, series));
        await executor.Client.RollBackAsync("codex", Ct);
        var state = (await executor.Client.FindRecipeAsync("codex", Ct))!.Runtime!;
        Assert.Equal(("0.180.0", null, RuntimeEventKind.RolledBack), (state.Version, state.Previous, state.Events[0].Kind));
        Assert.Equal("0.180.0", await RunAsync(executor, series));
        Assert.Empty(await ImagesAsync(Ct));
        await Assert.ThrowsAsync<AgentVersionException>(() => executor.Client.RollBackAsync("codex", Ct));
        await Assert.ThrowsAsync<AgentVersionException>(() => executor.Client.UpdateAsync("unknown", null, Ct));

        // The version that was taken back does not return by itself.
        await executor.StopAsync(Ct);
        await using var again = await StartAsync("OnStart");
        await Task.Delay(TimeSpan.FromSeconds(3), Ct);
        Assert.Equal("0.180.0", await RunAsync(again, Guid.NewGuid()));
    }

    [Fact]
    public async Task Should_Keep_The_Working_Version_When_An_Update_Is_Not_Good()
    {
        await _registry.PublishAsync("0.181.1", FakeRegistry.Program("0.181.1"), signed: false);
        await _registry.PublishAsync("0.181.2", FakeRegistry.Program("0.181.2"), damaged: true);
        await _registry.PublishAsync("0.181.3", program: null);
        await _registry.PublishAsync("0.181.4", FakeRegistry.Program("0.181.5"));
        await _registry.PublishAsync("0.181.6", FakeRegistry.Program("0.181.6", answer: "41"));
        await _registry.PublishAsync("0.181.7", "#!/bin/sh\nexit 1\n");
        await using var executor = await StartAsync("Manual");
        await WaitAsync(executor, static state => state.Version is not null);

        foreach (var (version, reason) in ((string, string)[])
        [
            ("0.181.1", "not signed"), ("0.181.2", "another content"), ("0.181.3", "does not have the program"), ("0.181.4", "another version"), ("0.181.6", "rehearsal failed"),
            ("0.181.7", "rehearsal failed"), ("0.181.8", "answered 404"), ("1.0.0", "not supported"),
        ])
        {
            await AskAsync(executor, "update", version);
            var state = await WaitAsync(executor, state => state.Updating is null && state.Events[0].Version == (version == "1.0.0" ? null : version) && state.Events[0].Detail?.Contains(reason, StringComparison.Ordinal) == true);
            Assert.Equal((RuntimeEventKind.Failed, "0.180.0", null), (state.Events[0].Kind, state.Version, state.Previous));
        }

        await AskAsync(executor, "update", "latest", HttpStatusCode.BadRequest);
        Assert.Equal("0.180.0", await RunAsync(executor, Guid.NewGuid()));
        Assert.Empty(await ImagesAsync(Ct));
        Assert.Empty(await executor.LeftoversAsync(Ct));
        Assert.Empty(Directory.EnumerateDirectories(_directory.Combine("state")));
        using var http = new HttpClient();
        Assert.Equal("Degraded", await http.GetStringAsync(new Uri(executor.Url, "/health/ready"), Ct));
    }

    [Fact]
    public async Task Should_Go_On_With_The_Old_Version_When_The_Executor_Crashes_During_An_Update()
    {
        _registry.Gate = new TaskCompletionSource();
        await using (var crashed = await StartAsync("OnStart"))
        {
            await WaitAsync(crashed, static state => state.Updating == "0.181.0");
            Assert.Equal("0.180.0", await RunAsync(crashed, null));
            await crashed.KillAsync(Ct);
        }

        _registry.Gate.SetResult();
        await using var executor = await StartAsync("Manual");
        var state = await WaitAsync(executor, static state => state.Events[0].Kind == RuntimeEventKind.Interrupted);

        Assert.Equal(("0.180.0", null), (state.Version, state.Updating));
        await AskAsync(executor, "update", "0.181.0");
        await WaitAsync(executor, static state => state.Version == "0.181.0");
    }

    [Fact]
    public async Task Should_Install_Exactly_The_Version_Of_The_Settings_When_It_Is_Pinned()
    {
        _registry.SetLatest("0.182.0");
        await using (var executor = await StartAsync("Pinned", "0.181.0"))
        {
            await WaitAsync(executor, static state => state.Version == "0.181.0");
        }

        _registry.SetLatest("0.180.0");
        await using var other = await StartAsync("OnStart");
        await Task.Delay(TimeSpan.FromSeconds(3), Ct);
        // A registry cannot lead back to an older version.
        Assert.Equal("0.181.0", (await other.Client.FindRecipeAsync("codex", Ct))!.Runtime!.Version);
    }

    [Fact]
    public async Task Should_Install_A_Version_When_The_Image_Of_The_Settings_Does_Not_Work()
    {
        await BuildAsync("#!/bin/sh\nexit 1\n");
        await using var executor = await StartAsync("OnStart");

        var state = await WaitAsync(executor, static state => state.Version == "0.181.0");

        Assert.Equal((null, RuntimeEventKind.Failed), (state.Previous, state.Events[1].Kind));
        Assert.StartsWith("The image of the settings:", state.Events[1].Detail, StringComparison.Ordinal);
    }

    internal static async Task<RuntimeState> WaitAsync(ExecutorProcess executor, Predicate<RuntimeState> done)
    {
        for (var attempt = 0; attempt < 300; attempt++)
        {
            if ((await executor.Client.FindRecipeAsync("codex", Ct))!.Runtime is { } state && done(state))
            {
                return state;
            }

            await Task.Delay(200, Ct);
        }

        throw new InvalidOperationException($"The state did not come:\n{executor.Log}");
    }

    private async Task BuildAsync(string program)
    {
        await File.WriteAllTextAsync(_directory.Combine("image", "codex"), program, Ct);
        _image = await ExecutorImage.DockerAsync(Ct, "build", "--quiet", _directory.Combine("image"));
    }

    private static async Task<string> RunAsync(ExecutorProcess executor, Guid? series, string instructions = "go")
    {
        InputFile[] files =
        [
            new("instructions.md", Encoding.UTF8.GetBytes(instructions)), new("question.json", "{}"u8.ToArray()), new("schema.json", "{}"u8.ToArray()), new("model.txt", Array.Empty<byte>()),
        ];
        string? version = null;
        await foreach (var item in executor.Client.RunAsync(Guid.NewGuid(), "codex", files, Ct, series))
        {
            if (item is SandboxEvent.Output { Line: var line } && line.StartsWith("codex-cli ", StringComparison.Ordinal))
            {
                version = line["codex-cli ".Length..];
            }
        }

        return version!;
    }

    internal static async Task AskAsync(ExecutorProcess executor, string action, string? version = null, HttpStatusCode? expected = null)
    {
        using var http = new HttpClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(executor.Url, $"/v1/recipes/codex/{action}"))
        {
            Content = action == "update" ? JsonContent.Create(new UpdateRequest(version), options: SandboxJson.Options) : null,
            Headers = { Authorization = new AuthenticationHeaderValue("Bearer", executor.Token) },
        };
        using var response = await http.SendAsync(request, Ct);
        Assert.Equal(expected ?? (action == "update" ? HttpStatusCode.Accepted : HttpStatusCode.OK), response.StatusCode);
    }

    private async Task<string[]> ImagesAsync(CancellationToken ct) => (await ExecutorImage.DockerAsync(
        ct, "image", "ls", "--quiet", "--no-trunc", "--filter", $"label=auditmesh.installation={_installation}", "--filter", "label=auditmesh.runtime")).Split('\n', StringSplitOptions.RemoveEmptyEntries);

    private Task<ExecutorProcess> StartAsync(string policy, string? version = null)
    {
        var settings = new Dictionary<string, string>(_registry.Settings)
        {
            ["StateDirectory"] = _directory.Combine("state"),
            ["Recipes:codex:Image"] = _image,
            ["Recipes:codex:Command:0"] = "run-agent",
            ["Recipes:codex:Environment:PROVIDER_KEY"] = "{token}",
            ["Recipes:codex:Provider:Url"] = "https://provider.invalid",
            ["Recipes:codex:Provider:Paths:0"] = "/v1/responses",
            ["Recipes:codex:Provider:CredentialFile"] = _directory.Combine("credential"),
            ["Recipes:codex:Updates:Program"] = "codex",
            ["Recipes:codex:Updates:Policy"] = policy,
        };
        if (version is not null)
        {
            settings["Recipes:codex:Updates:Version"] = version;
        }

        return ExecutorProcess.StartAsync(image.Executor, settings, Ct, _installation);
    }
}
