using System.Text.Json.Nodes;

namespace Levante.AuditMesh.Tests.Deployment;

/// <summary>Real containers, from the first start to a new version. Only the fake agent works: no model is called.</summary>
public sealed class LifecycleTests
{
    private const string PostgresImage = "postgres:18.7-alpine3.23@sha256:339a86bf416979bb4d3d2e30a1f9e096e7302564faff4151b804cf53463059d5";

    [Fact]
    public async Task Should_Audit_And_Keep_Everything_When_The_Installation_Is_Restarted()
    {
        using var timeout = StartTimeout();
        var ct = timeout.Token;
        await using var installation = await Installation.CreateAsync(Images.Old, ct);
        Assert.Contains("main: valid", (await installation.ComposeAsync(ct, "run", "--rm", "--no-deps", "-T", "host", "validate", "/config/auditmesh.yaml")).Succeeded(), StringComparison.Ordinal);
        await installation.StartAsync(ct);

        var run = await installation.AuditAsync(ct);

        using var portal = await installation.SignInAsync(ct);
        var report = await Installation.ReadAsync(portal, $"{Installation.Runs}/{run}/report", ct);
        Assert.NotEmpty(report["findings"]!.AsArray());
        foreach (var name in (string[])["postgres", "host", "portal"])
        {
            Assert.NotEqual("0", (await installation.ComposeAsync(ct, "exec", "--no-tty", name, "id", "-u")).Succeeded().Trim());
        }

        // Not even its own files can be changed by a process that was taken over, and the sources never.
        Assert.NotEqual(0, (await installation.ComposeAsync(ct, "exec", "--no-tty", "host", "touch", "/app/x")).ExitCode);
        Assert.NotEqual(0, (await installation.ComposeAsync(ct, "exec", "--no-tty", "host", "touch", "/sources/example/x")).ExitCode);
        await RequireNoSecretsAsync(installation, ct);

        (await installation.ComposeAsync(ct, "kill")).Succeeded();
        await installation.StartAsync(ct);

        // The same session: its key did not change.
        Assert.True(JsonNode.DeepEquals(report, await Installation.ReadAsync(portal, $"{Installation.Runs}/{run}/report", ct)));
        await installation.AuditAsync(ct);
    }

    [Fact]
    public async Task Should_Return_To_The_Old_Version_When_The_Backup_Before_The_Upgrade_Is_Restored()
    {
        using var timeout = StartTimeout();
        var ct = timeout.Token;
        await using var installation = await Installation.CreateAsync(Images.Old, ct);
        // The files of evidence are common to all processes, and none of them may survive an upgrade or a restore.
        await installation.SetAsync(ct, ("COMPOSE_PROFILES", "database,workers"), ("AUDITMESH_WORKERS", "2"));
        await installation.StartAsync(ct);
        await RequireWorkersAsync(installation, Images.Old, ct);
        var before = await installation.AuditAsync(ct);
        Assert.Equal(Images.Old, await installation.VersionAsync(ct));

        var backup = (await installation.RunAsync("./backup.sh", ct)).Succeeded().Trim();
        await installation.SetAsync(ct, ("AUDITMESH_VERSION", Images.New));
        await installation.StartAsync(ct);

        Assert.Equal(Images.New, await installation.VersionAsync(ct));
        await RequireWorkersAsync(installation, Images.New, ct);
        var after = await installation.AuditAsync(ct);
        Assert.Equal([after, before], await installation.RunIdsAsync(ct));

        var running = await installation.RunAsync("./restore.sh", ct, backup, "--replace");
        (await installation.ComposeAsync(ct, "stop", "host", "portal")).Succeeded();
        var forgotten = await installation.RunAsync("./restore.sh", ct, backup, "--replace");
        (await installation.ComposeAsync(ct, "stop", "worker")).Succeeded();
        var careless = await installation.RunAsync("./restore.sh", ct, backup);
        await installation.SetAsync(ct, ("AUDITMESH_VERSION", Images.Old));
        (await installation.RunAsync("./restore.sh", ct, backup, "--replace")).Succeeded();
        await installation.StartAsync(ct);

        Assert.Contains("is running", running.Output, StringComparison.Ordinal);
        Assert.Contains("is running", forgotten.Output, StringComparison.Ordinal);
        Assert.Contains("not empty", careless.Output, StringComparison.Ordinal);
        Assert.All((CommandResult[])[running, forgotten, careless], static result => Assert.NotEqual(0, result.ExitCode));
        Assert.Equal(Images.Old, await installation.VersionAsync(ct));
        Assert.Equal([before], await installation.RunIdsAsync(ct));
        await RequireWorkersAsync(installation, Images.Old, ct);
    }

    [Fact]
    public async Task Should_Move_To_Another_Machine_With_A_Database_Of_Its_Own_When_A_Backup_Is_Restored()
    {
        using var timeout = StartTimeout();
        var ct = timeout.Token;
        string backup, run;
        using var directory = new TemporaryBackup();
        await using (var old = await Installation.CreateAsync(Images.Old, ct))
        {
            await old.StartAsync(ct);
            run = await old.AuditAsync(ct);
            backup = (await old.RunAsync("./backup.sh", ct, directory.Path)).Succeeded().Trim();
        }

        await using var installation = await Installation.CreateAsync(Images.Old, ct);
        var server = $"{installation.Name}-db";
        await installation.SetAsync(ct, ("COMPOSE_PROFILES", ""), ("AUDITMESH_DATABASE_HOST", server), ("AUDITMESH_DATABASE_NAME", "audit"), ("AUDITMESH_DATABASE_USER", "audit_owner"));
        // Not a part of the installation. It has to exist in a network of the installation first.
        (await installation.ComposeAsync(ct, "create", "portal")).Succeeded();
        (await installation.RunAsync("docker", ct, "run", "--detach", "--name", server, "--network", $"{installation.Name}_front", "--tmpfs", "/var/lib/postgresql",
            "--env", "POSTGRES_USER=audit_owner", "--env", "POSTGRES_DB=audit", "--env", "POSTGRES_PASSWORD_FILE=/password",
            "--volume", $"{installation.Combine("secrets/database-password")}:/password:ro", PostgresImage)).Succeeded();
        try
        {
            while ((await installation.RunAsync("docker", ct, "exec", server, "pg_isready", "--host", "127.0.0.1", "--username", "audit_owner")).ExitCode != 0)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(250), ct);
            }

            (await installation.RunAsync("./restore.sh", ct, backup)).Succeeded();
            await installation.StartAsync(ct);

            Assert.DoesNotContain("postgres", (await installation.ComposeAsync(ct, "ps", "--all", "--services")).Succeeded(), StringComparison.Ordinal);
            Assert.Equal([run], await installation.RunIdsAsync(ct));
            using var client = installation.CreateApiClient();
            var finding = Installation.Text((await Installation.ReadAsync(client, "/api/v1/workspaces/main/findings", ct))["items"]![0]!, "id");
            // The files of evidence came with the backup.
            var evidence = await Installation.ReadAsync(client, $"/api/v1/workspaces/main/findings/{finding}/evidence", ct);
            Assert.DoesNotContain("damaged", evidence.ToJsonString(), StringComparison.OrdinalIgnoreCase);
            Assert.Contains("excerpt", evidence.ToJsonString(), StringComparison.OrdinalIgnoreCase);

            await File.AppendAllTextAsync(Path.Combine(backup, "database.dump"), "x", ct);
            Assert.Contains("damaged", (await installation.RunAsync("./restore.sh", ct, backup, "--replace")).Output, StringComparison.Ordinal);
        }
        finally
        {
            await installation.RunAsync("docker", CancellationToken.None, "rm", "--force", "--volumes", server);
        }
    }

    [Fact]
    public async Task Should_Reach_The_Executor_And_Not_Start_Without_A_Secret()
    {
        using var timeout = StartTimeout();
        var ct = timeout.Token;
        await using var installation = await Installation.CreateAsync(Images.Old, ct, "--executor");
        var image = (await installation.RunAsync("docker", ct, "image", "inspect", $"auditmesh-executor:{Images.Old}", "--format", "{{.Id}}")).Succeeded().Trim();
        // A recipe that is complete, so the agent counts as available. Nobody asks it anything.
        await ChangeAsync("executor.json", settings => settings["Executor"]!["Recipes"] = new JsonObject
        {
            ["codex"] = new JsonObject
            {
                ["Image"] = image,
                ["Command"] = new JsonArray("run-agent"),
                ["Provider"] = new JsonObject { ["Url"] = "https://provider.example", ["Paths"] = new JsonArray("/v1/responses"), ["CredentialFile"] = "/run/credentials/agents/codex" },
            },
        });
        await ChangeAsync("host.json", static settings => settings["Agents"] = new JsonObject { ["Enabled"] = new JsonArray("codex") });
        await File.WriteAllTextAsync(installation.Combine("secrets/agents/codex"), "synthetic", ct);
        var password = installation.Combine("secrets/database-password");
        var secret = await File.ReadAllTextAsync(password, ct);

        await File.WriteAllTextAsync(password, "", ct);
        var refused = await installation.ComposeAsync(ct, "run", "--rm", "--no-deps", "-T", "migrations");
        await File.WriteAllTextAsync(password, secret, ct);
        await installation.StartAsync(ct);

        Assert.NotEqual(0, refused.ExitCode);
        Assert.Contains("Database:PasswordFile: the file is empty.", refused.Output, StringComparison.Ordinal);
        using var client = installation.CreateApiClient();
        var codex = (await Installation.ReadAsync(client, "/api/v1/providers", ct)).AsArray().Single(static item => Installation.Text(item!, "id") == "codex")!;
        Assert.True((bool)codex["enabled"]! && (bool)codex["available"]!, codex.ToJsonString());
        await RequireNoSecretsAsync(installation, ct);

        async Task ChangeAsync(string name, Action<JsonNode> change)
        {
            var path = installation.Combine($"config/{name}");
            var settings = JsonNode.Parse(await File.ReadAllTextAsync(path, ct))!;
            change(settings);
            await File.WriteAllTextAsync(path, settings.ToJsonString(), ct);
        }
    }

    /// <summary>Neither somebody who can look at the containers nor a reader of the log gets a secret.</summary>
    private static async Task RequireNoSecretsAsync(Installation installation, CancellationToken ct)
    {
        var containers = (await installation.ComposeAsync(ct, "ps", "--all", "--quiet")).Succeeded().Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.NotEmpty(containers);
        var visible = (await installation.RunAsync("docker", ct, ["inspect", .. containers])).Succeeded() + (await installation.ComposeAsync(ct, "logs", "--no-color")).Succeeded();
        foreach (var file in System.IO.Directory.EnumerateFiles(installation.Combine("secrets"), "*", SearchOption.AllDirectories))
        {
            Assert.DoesNotContain((await File.ReadAllTextAsync(file, ct)).Trim(), visible, StringComparison.Ordinal);
        }

        Assert.DoesNotContain(installation.Token, visible, StringComparison.Ordinal);
    }

    /// <summary>The Host and two workers, all with the same version and all taking work.</summary>
    private static async Task RequireWorkersAsync(Installation installation, string version, CancellationToken ct)
    {
        using var client = installation.CreateApiClient();
        JsonNode state;
        // The processes of before are forgotten after a minute without a sign of life.
        do
        {
            await Task.Delay(TimeSpan.FromMilliseconds(500), ct);
            state = await Installation.ReadAsync(client, "/api/v1/system/state", ct);
        }
        while (state["workers"]!.AsArray().Count(item => Installation.Text(item!, "version") == version && item!["problem"] is null) != 3);
        Assert.DoesNotContain("workerRefused", state["alerts"]!.AsArray().Select(static item => (string?)item));
    }

    private static CancellationTokenSource StartTimeout()
    {
        var source = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        source.CancelAfter(TimeSpan.FromMinutes(5));
        return source;
    }

    private sealed class TemporaryBackup : IDisposable
    {
        public string Path { get; } = System.IO.Directory.CreateTempSubdirectory("auditmesh-backup-").FullName;

        public void Dispose() => System.IO.Directory.Delete(Path, recursive: true);
    }
}
