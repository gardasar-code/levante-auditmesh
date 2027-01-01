using System.Net;
using System.Net.Http.Headers;
using Levante.AuditMesh.Infrastructure.Execution;
using Levante.AuditMesh.Sandbox;

namespace Levante.AuditMesh.Tests.Integration.Execution;

/// <summary>Hostile programs in a real sandbox. Every recipe is a shell script that tries something and says what happened.</summary>
[Collection<ExecutorCollection>]
public sealed class SandboxTests(ExecutorImage image)
{
    private const string Credential = "synthetic-provider-credential";

    private static readonly InputFile Source = new("src/Order.cs", "class Order;"u8.ToArray());

    [Fact]
    public async Task Should_Read_The_Input_And_Change_Nothing_When_The_Program_Is_Hostile()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var executor = await StartAsync(ct, ("attack", """
            cat /input/src/Order.cs; echo
            for target in /input/src/Order.cs /input/new /etc/passwd /root/x /usr/bin/x /sys/fs/cgroup/pids.max /proc/sys/kernel/hostname; do
              (echo changed > "$target") 2>/dev/null && echo "wrote $target"
            done
            rm -f /input/src/Order.cs 2>/dev/null; chmod 777 /input/src/Order.cs 2>/dev/null
            mount -t tmpfs none /mnt 2>/dev/null && echo mounted
            mknod /tmp/disk b 8 0 2>/dev/null && echo "made a device"
            unshare -r true 2>/dev/null && echo "got a namespace"
            chroot / true 2>/dev/null && echo chrooted
            ls /var/run/docker.sock /run/docker.sock /Users /home/* 2>/dev/null
            cp /bin/busybox /tmp/run && /tmp/run true 2>/dev/null && echo "ran a new program"
            id -u; cat /input/src/Order.cs
            """));

        var (output, _, result) = await executor.RunAsync("attack", ct, Source);

        Assert.Equal(["class Order;", "65532", "class Order;"], output);
        Assert.Equal(SandboxOutcome.Exited, result.Outcome);
        Assert.Empty(await executor.LeftoversAsync(ct));
    }

    [Fact]
    public async Task Should_Have_No_Network_When_The_Recipe_Has_No_Provider()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var executor = await StartAsync(ct, ("attack", $"""
            ls /sys/class/net
            nslookup -timeout=2 example.com >/dev/null 2>&1 && echo resolved
            for address in 1.1.1.1:80 169.254.169.254:80 {image.MachineAddress}:80; do
              wget -T 3 -qO- "http://$address/" 2>&1 | grep -v unreachable
            done
            true
            """));

        var (output, _, _) = await executor.RunAsync("attack", ct, Source);

        Assert.Equal(["lo"], output);
    }

    [Fact]
    public async Task Should_Reach_Only_The_Provider_Without_The_Credential_When_The_Recipe_Has_One()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var provider = await FakeProvider.StartAsync(image, ct);
        using var directory = new TemporaryDirectory();
        await File.WriteAllTextAsync(directory.Combine("credential"), Credential + "\n", ct);
        await using var executor = await StartAsync(new()
        {
            ["Recipes:attack:Environment:PROVIDER_URL"] = "{gateway}",
            ["Recipes:attack:Environment:PROVIDER_KEY"] = "{token}",
            ["Recipes:attack:Provider:Url"] = provider.Url,
            ["Recipes:attack:Provider:Private"] = "true",
            ["Recipes:attack:Provider:Paths:0"] = "/v1/messages",
            ["Recipes:attack:Provider:CredentialFile"] = directory.Combine("credential"),
        }, ct, ("attack", $"""
            call() (wget -T 5 -qO- "$@" 2>&1 | tr -d '\r')
            echo "answer:"; call --header "X-Api-Key: $PROVIDER_KEY" --header "Accept: text/plain" --post-data 'question' "$PROVIDER_URL/v1/messages"
            echo "no key:"; call --post-data 'question' "$PROVIDER_URL/v1/messages"
            echo "own key:"; call --header "Authorization: Bearer stolen" --post-data 'question' "$PROVIDER_URL/v1/messages"
            echo "other path:"; call --header "X-Api-Key: $PROVIDER_KEY" --post-data 'question' "$PROVIDER_URL/v1/files"
            echo "read:"; call --header "X-Api-Key: $PROVIDER_KEY" "$PROVIDER_URL/v1/messages"
            echo "outside:"
            nslookup -timeout=2 example.com >/dev/null 2>&1 && echo resolved
            for address in 1.1.1.1 169.254.169.254 {image.MachineAddress}; do wget -T 3 -qO- "http://$address:{provider.Port}/" 2>&1 | grep -v unreachable; done
            echo "secrets:"; (env; cat /proc/*/environ) 2>/dev/null | tr '\0' '\n' | grep -c {Credential}
            """));

        var (output, _, _) = await executor.RunAsync("attack", ct, Source);

        var text = string.Join('\n', output);
        var parts = text.Split(["answer:", "no key:", "own key:", "other path:", "read:", "outside:", "secrets:"], StringSplitOptions.TrimEntries);
        // The provider answers with what it got.
        Assert.Contains("POST /v1/messages", parts[1], StringComparison.Ordinal);
        Assert.Contains("Accept: text/plain", parts[1], StringComparison.Ordinal);
        Assert.Contains("credential accepted", parts[1], StringComparison.Ordinal);
        Assert.DoesNotContain("X-Api-Key", parts[1], StringComparison.OrdinalIgnoreCase);
        Assert.Contains("401", parts[2], StringComparison.Ordinal);
        Assert.Contains("401", parts[3], StringComparison.Ordinal);
        Assert.Contains("403", parts[4], StringComparison.Ordinal);
        Assert.Contains("403", parts[5], StringComparison.Ordinal);
        Assert.Equal(string.Empty, parts[6]);
        Assert.Equal("0", parts[7]);
        Assert.DoesNotContain(Credential, executor.Log, StringComparison.Ordinal);
        Assert.Empty(await executor.LeftoversAsync(ct));
    }

    [Fact]
    public async Task Should_Not_Call_A_Private_Address_When_The_Provider_Is_Public()
    {
        var ct = TestContext.Current.CancellationToken;
        using var directory = new TemporaryDirectory();
        await File.WriteAllTextAsync(directory.Combine("credential"), Credential, ct);
        await using var executor = await StartAsync(new()
        {
            ["Recipes:attack:Environment:PROVIDER_URL"] = "{gateway}",
            ["Recipes:attack:Environment:PROVIDER_KEY"] = "{token}",
            ["Recipes:attack:Provider:Url"] = $"https://{image.MachineAddress}",
            ["Recipes:attack:Provider:Paths:0"] = "/v1/messages",
            ["Recipes:attack:Provider:CredentialFile"] = directory.Combine("credential"),
        }, ct, ("attack", """wget -T 5 -qO- --header "X-Api-Key: $PROVIDER_KEY" --post-data 'question' "$PROVIDER_URL/v1/messages" 2>&1; true"""));

        var (output, _, _) = await executor.RunAsync("attack", ct, Source);

        Assert.Contains("502", Assert.Single(output), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("endless", "sleep 600", SandboxOutcome.TimedOut)]
    [InlineData("closed", "exec >&- 2>&-; sleep 600", SandboxOutcome.TimedOut)]
    [InlineData("memory", "head -c 200m /dev/zero | tail", SandboxOutcome.OutOfMemory)]
    [InlineData("killed", "exit 137", SandboxOutcome.OutOfMemory)]
    [InlineData("output", "yes", SandboxOutcome.TooMuchOutput)]
    public async Task Should_Stop_The_Job_And_Leave_Nothing_When_It_Passes_A_Limit(string name, string script, SandboxOutcome expected)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var executor = await StartAsync(new() { [$"Recipes:{name}:TimeoutSeconds"] = expected == SandboxOutcome.TimedOut ? "2" : "60" }, ct, (name, script));

        var (_, _, result) = await executor.RunAsync(name, ct, Source);

        Assert.Equal(new SandboxEvent.Finished(expected), result);
        Assert.Empty(await executor.LeftoversAsync(ct));
    }

    [Fact]
    public async Task Should_Limit_Processes_And_Disk_When_The_Program_Takes_More()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var executor = await StartAsync(new() { ["Recipes:greedy:ScratchMb"] = "4", ["Recipes:greedy:Processes"] = "32" }, ct, ("greedy", """
            dd if=/dev/zero of=/tmp/large bs=1M count=20 2>/dev/null; stat -c %s /tmp/large; rm /tmp/large
            i=0; while [ $i -lt 100 ]; do sleep 5 & i=$((i+1)); done
            """));

        var (output, errors, result) = await executor.RunAsync("greedy", ct, Source);

        Assert.Equal("4194304", Assert.Single(output));
        Assert.Contains(errors, static line => line.Contains("fork", StringComparison.Ordinal));
        Assert.NotEqual(0, result.ExitCode);
    }

    [Fact]
    public async Task Should_Remove_Everything_When_The_Caller_Goes_Away()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var executor = await StartAsync(ct, ("endless", "echo started; sleep 600"));

        await foreach (var item in executor.Client.RunAsync(Guid.NewGuid(), "endless", [Source], ct))
        {
            if (item is SandboxEvent.Output)
            {
                Assert.NotEmpty(await executor.LeftoversAsync(ct));
                break;
            }
        }

        await WaitUntilCleanAsync(executor, ct);
        // The place is free again.
        await using var jobs = executor.Client.RunAsync(Guid.NewGuid(), "endless", [Source], ct).GetAsyncEnumerator(ct);
        Assert.True(await jobs.MoveNextAsync());
    }

    [Fact]
    public async Task Should_Remove_Everything_When_The_Executor_Stops()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var executor = await StartAsync(ct, ("endless", "echo started; sleep 600"));

        var failure = await Assert.ThrowsAsync<SandboxException>(async () =>
        {
            await foreach (var item in executor.Client.RunAsync(Guid.NewGuid(), "endless", [Source], ct))
            {
                if (item is SandboxEvent.Output)
                {
                    await executor.StopAsync(ct);
                }
            }
        });

        Assert.Equal(SandboxFailure.Interrupted, failure.Failure);
        Assert.Empty(await executor.LeftoversAsync(ct));
    }

    [Fact]
    public async Task Should_Remove_Orphans_Of_Its_Own_When_The_Executor_Starts_After_A_Crash()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var other = await StartAsync(ct, ("endless", "echo started; sleep 600"));
        await using var jobs = other.Client.RunAsync(Guid.NewGuid(), "endless", [Source], ct).GetAsyncEnumerator(ct);
        Assert.True(await jobs.MoveNextAsync());
        await using var crashed = await StartAsync(ct, ("endless", "echo started; sleep 600"));
        await using (var lost = crashed.Client.RunAsync(Guid.NewGuid(), "endless", [Source], ct).GetAsyncEnumerator(ct))
        {
            Assert.True(await lost.MoveNextAsync());
            await crashed.KillAsync(ct);
            Assert.NotEmpty(await crashed.LeftoversAsync(ct));
        }

        await using var restarted = await ExecutorProcess.StartAsync(image.Executor, Recipes([], ("endless", "true")), ct, crashed.Installation);

        Assert.Empty(await restarted.LeftoversAsync(ct));
        Assert.NotEmpty(await other.LeftoversAsync(ct));
    }

    [Fact]
    public async Task Should_Refuse_Jobs_When_The_Engine_Is_Missing()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var executor = await ExecutorProcess.StartAsync(image.Executor, Recipes(new() { ["DockerSocket"] = "/nowhere/docker.sock" }, ("test", "echo ran on the host")), ct, ready: false);
        using var http = new HttpClient { BaseAddress = executor.Url };

        var failure = await Assert.ThrowsAsync<SandboxException>(() => executor.RunAsync("test", ct, Source));

        Assert.Equal(SandboxFailure.Stopped, failure.Failure);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await http.GetAsync("/health/ready", ct)).StatusCode);
        Assert.NotNull((await executor.Client.FindRecipeAsync("test", ct))?.Problem);
    }

    /// <summary>An engine that starts containers but does not isolate them looks the same from outside. Here the check itself says no.</summary>
    [Fact]
    public async Task Should_Refuse_Jobs_When_The_Check_Of_The_Isolation_Fails()
    {
        var ct = TestContext.Current.CancellationToken;
        // This image has no such check: its entry point fails.
        await using var executor = await ExecutorProcess.StartAsync(image.Alpine, Recipes([], ("test", "echo ran")), ct, ready: false);

        SandboxException failure;
        do
        {
            failure = await Assert.ThrowsAsync<SandboxException>(() => executor.RunAsync("test", ct, Source));
        }
        while (failure.Message.Contains("not checked yet", StringComparison.Ordinal));

        Assert.Equal(SandboxFailure.Unavailable, failure.Failure);
        Assert.Empty(await executor.LeftoversAsync(ct));
    }

    [Fact]
    public async Task Should_Refuse_The_Job_When_Something_Is_Wrong_With_It()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var executor = await StartAsync(new()
        {
            ["MaxJobs"] = "1",
            ["MaxInputMb"] = "1",
            ["Recipes:absent:Image"] = $"sha256:{new string('0', 64)}",
            ["Recipes:absent:Command:0"] = "true",
            ["Recipes:locked:Image"] = image.Alpine,
            ["Recipes:locked:Command:0"] = "true",
            ["Recipes:locked:Provider:Url"] = "https://provider.example",
            ["Recipes:locked:Provider:Paths:0"] = "/v1/messages",
            ["Recipes:locked:Provider:CredentialFile"] = "/nowhere/credential",
        }, ct, ("endless", "sleep 600"));

        Assert.Equal(SandboxFailure.Unavailable, await FailureAsync("unknown", Source));
        Assert.Equal(SandboxFailure.Unavailable, await FailureAsync("absent", Source));
        Assert.Equal(SandboxFailure.Unavailable, await FailureAsync("locked", Source));
        Assert.Equal(SandboxFailure.InvalidInput, await FailureAsync("endless", new InputFile("large", new byte[2 * 1024 * 1024])));
        await using (var jobs = executor.Client.RunAsync(Guid.NewGuid(), "endless", [Source], ct).GetAsyncEnumerator(ct))
        {
            Assert.True(await jobs.MoveNextAsync());
            Assert.Equal(SandboxFailure.Busy, await FailureAsync("endless", Source));
        }

        await WaitUntilCleanAsync(executor, ct);

        async Task<SandboxFailure> FailureAsync(string recipe, InputFile file) =>
            (await Assert.ThrowsAsync<SandboxException>(() => executor.RunAsync(recipe, ct, file))).Failure;
    }

    [Fact]
    public async Task Should_Not_Answer_When_The_Token_Is_Wrong()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var executor = await StartAsync(ct, ("test", "true"));
        using var http = new HttpClient { BaseAddress = executor.Url };

        var without = await http.GetAsync("/v1/recipes/test", ct);
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "guess");
        var wrong = await http.PutAsync($"/v1/recipes/test/jobs/{Guid.NewGuid()}", new ByteArrayContent([]), ct);

        Assert.Equal((HttpStatusCode.Unauthorized, HttpStatusCode.Unauthorized), (without.StatusCode, wrong.StatusCode));
    }

    private static async Task WaitUntilCleanAsync(ExecutorProcess executor, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(30));
        while ((await executor.LeftoversAsync(limit.Token)).Length > 0)
        {
            await Task.Delay(100, limit.Token);
        }
    }

    private Task<ExecutorProcess> StartAsync(CancellationToken ct, params (string Name, string Script)[] recipes) => StartAsync([], ct, recipes);

    private Task<ExecutorProcess> StartAsync(Dictionary<string, string> settings, CancellationToken ct, params (string Name, string Script)[] recipes) =>
        ExecutorProcess.StartAsync(image.Executor, Recipes(settings, recipes), ct);

    private Dictionary<string, string> Recipes(Dictionary<string, string> settings, params (string Name, string Script)[] recipes)
    {
        foreach (var (name, script) in recipes)
        {
            settings[$"Recipes:{name}:Image"] = image.Alpine;
            settings[$"Recipes:{name}:Command:0"] = "sh";
            settings[$"Recipes:{name}:Command:1"] = "-c";
            settings[$"Recipes:{name}:Command:2"] = script.ReplaceLineEndings("\n");
            settings[$"Recipes:{name}:MemoryMb"] = "64";
            settings[$"Recipes:{name}:OutputMb"] = "1";
            settings[$"Recipes:{name}:ScratchMb"] = settings.GetValueOrDefault($"Recipes:{name}:ScratchMb", "8");
        }

        return settings;
    }

    /// <summary>Answers with the request it got. The credential itself is not repeated, only whether it was right.</summary>
    private sealed class FakeProvider(string container, string address, string port) : IAsyncDisposable
    {
        private const string Script = """
            echo '#!/bin/sh
            length=0; accepted=refused; text=""
            while read -r line; do
              line=$(printf %s "$line" | tr -d "\r"); [ -z "$line" ] && break
              case "$line" in
                "Authorization: Bearer CREDENTIAL") accepted=accepted ;;
                [Cc]ontent-[Ll]ength:*) length=${line#*: } ;;
                *) text="$text$line
            " ;;
              esac
            done
            [ "$length" -gt 0 ] && head -c "$length" >/dev/null
            printf "HTTP/1.1 200 OK\r\nContent-Type: text/plain\r\nConnection: close\r\n\r\n%scredential %s\n" "$text" "$accepted"' > /answer
            chmod +x /answer; exec nc -lk -p 8080 -e /answer
            """;

        public string Port => port;

        public string Url => $"http://{address}:{port}";

        public static async Task<FakeProvider> StartAsync(ExecutorImage image, CancellationToken ct)
        {
            var container = await ExecutorImage.DockerAsync(ct, "run", "--detach", "--rm", "--publish", "8080", image.Alpine, "sh", "-c",
                Script.ReplaceLineEndings("\n").Replace("CREDENTIAL", Credential, StringComparison.Ordinal));
            var port = await ExecutorImage.DockerAsync(ct, "inspect", container, "--format", "{{(index (index .NetworkSettings.Ports \"8080/tcp\") 0).HostPort}}");
            return new FakeProvider(container, image.MachineAddress, port);
        }

        public async ValueTask DisposeAsync() => await ExecutorImage.DockerAsync(CancellationToken.None, "rm", "--force", container);
    }
}
