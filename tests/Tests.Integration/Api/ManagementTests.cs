using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Levante.AuditMesh.Application.Agents;
using Levante.AuditMesh.Application.Runs;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Runs;
using Levante.AuditMesh.Domain.Workspaces;
using Levante.AuditMesh.Tests.Integration.Persistence;
using Levante.AuditMesh.Tests.SchemaServer;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Levante.AuditMesh.Tests.Integration.Api;

/// <summary>Schedules, agents, connections and the state of the system, as an operator and an administrator see them.</summary>
public sealed class ManagementTests(PostgresFixture postgres) : IAsyncLifetime
{
    private const string Api = "/api/v1";
    private const string Schedules = Api + "/workspaces/shop/schedules";
    private const string Connections = Api + "/workspaces/shop/connections";
    private const string Night = "0 30 2 * * ?";

    private readonly RecordingVersions _versions = new();
    private AuditHost _host = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => _host = await CreateAsync();

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    [Fact]
    public async Task Should_Keep_A_Schedule_When_An_Operator_Creates_Changes_Pauses_And_Deletes_It()
    {
        var created = await SendAsync("operator", HttpMethod.Put, Schedules + "/weekly", Schedule(repositories: ["orders-api"]));
        Assert.Equal((1, false), (created.GetProperty("version").GetInt64(), created.GetProperty("paused").GetBoolean()));

        var shown = await FindAsync("weekly");
        Assert.Equal(("operator", "Europe/Madrid", 3), (Text(shown, "origin"), Text(shown, "timeZone"), (await DetailsAsync("weekly")).GetProperty("next").GetArrayLength()));

        await SendAsync("operator", HttpMethod.Post, Schedules + "/weekly/pause", new { paused = true, expectedVersion = 1 });
        var changed = await SendAsync("operator", HttpMethod.Put, Schedules + "/weekly", Schedule("0 0 5 ? * MON", expectedVersion: 2));
        Assert.Equal((3, true), (changed.GetProperty("version").GetInt64(), changed.GetProperty("paused").GetBoolean()));

        // Neither a pause nor a schedule of an operator is lost when the Host starts with a changed file.
        await SendAsync("operator", HttpMethod.Post, Schedules + "/nightly/pause", new { paused = true, expectedVersion = 1 });
        await _host.ApplyAsync(static settings => settings with { Provider = "codex" }, Ct);
        Assert.True((await FindAsync("weekly")).GetProperty("paused").GetBoolean());
        Assert.True((await FindAsync("nightly")).GetProperty("paused").GetBoolean());
        Assert.Equal(0, (await DetailsAsync("weekly")).GetProperty("next").GetArrayLength());

        await SendAsync("operator", HttpMethod.Delete, Schedules + "/weekly?expectedVersion=3");
        Assert.Equal(["nightly"], (await GetAsync("viewer", Schedules)).EnumerateArray().Select(static item => Text(item.GetProperty("schedule"), "id")));
    }

    [Fact]
    public async Task Should_Refuse_A_Schedule_When_It_Is_Not_Valid_Or_Not_Of_The_Operator()
    {
        using var client = _host.Client("operator");
        await SendAsync("operator", HttpMethod.Put, Schedules + "/weekly", Schedule());

        await RefusedAsync(HttpStatusCode.PreconditionFailed, "/weekly", Schedule());
        await RefusedAsync(HttpStatusCode.PreconditionFailed, "/weekly", Schedule(expectedVersion: 7));
        Assert.Contains("settings file", await RefusedAsync(HttpStatusCode.BadRequest, "/nightly", Schedule(expectedVersion: 1)));
        Assert.Contains("Quartz", await RefusedAsync(HttpStatusCode.BadRequest, "/other", Schedule("every night")));
        Assert.Contains("15 minutes", await RefusedAsync(HttpStatusCode.BadRequest, "/other", Schedule("0 * * * * ?")));
        Assert.Contains("future", await RefusedAsync(HttpStatusCode.BadRequest, "/other", Schedule("0 0 0 1 1 ? 2020")));
        Assert.Contains("time zone", await RefusedAsync(HttpStatusCode.BadRequest, "/other", Schedule(timeZone: "Europe/Atlantis")));
        Assert.Contains("repository", await RefusedAsync(HttpStatusCode.BadRequest, "/other", Schedule(repositories: ["unknown"])));
        Assert.Contains("group", await RefusedAsync(HttpStatusCode.BadRequest, "/other", Schedule(group: "unknown")));
        Assert.Contains("lowercase", await RefusedAsync(HttpStatusCode.BadRequest, "/Not%20An%20Id", Schedule()));
        using var deleted = await AuditHost.SendAsync(client, HttpMethod.Delete, Schedules + "/nightly?expectedVersion=1", null, "delete", Ct);
        Assert.Equal(HttpStatusCode.BadRequest, deleted.StatusCode);
        Assert.Equal(2, (await GetAsync("viewer", Schedules)).GetArrayLength());

        async Task<string> RefusedAsync(HttpStatusCode expected, string path, object body)
        {
            using var response = await AuditHost.SendAsync(client, HttpMethod.Put, Schedules + path, body, Guid.NewGuid().ToString(), Ct);
            var text = await response.Content.ReadAsStringAsync(Ct);
            Assert.True(expected == response.StatusCode, $"{path}: {response.StatusCode} {text}");
            return text;
        }
    }

    [Fact]
    public async Task Should_Start_Exactly_What_The_Schedule_Says_And_Stop_When_Its_Repository_Is_Gone()
    {
        await SendAsync("operator", HttpMethod.Put, Schedules + "/only-api", Schedule(repositories: ["orders-api"]));

        await FireAsync("only-api");
        var last = (await DetailsAsync("only-api")).GetProperty("last");
        Assert.Equal(("schedule", "only-api"), (Text(last, "trigger"), Text(last, "scheduleId")));
        var run = await GetAsync("viewer", $"{AuditHost.Runs}/{Text(last, "id")}");
        Assert.Equal(["orders-api"], run.GetProperty("snapshots").EnumerateArray().Select(static item => Text(item, "repository")));

        await _host.ApplyAsync(static settings => settings with { Repositories = [.. settings.Repositories.Skip(1)], Relationships = [] }, Ct);
        Assert.False((await FindAsync("only-api")).GetProperty("active").GetBoolean());
        await FireAsync("only-api");
        Assert.Equal(Text(last, "id"), Text((await DetailsAsync("only-api")).GetProperty("last"), "id"));

        // It comes back with the repository, and the file wins when it has a schedule of the same name.
        await _host.ApplyAsync(static settings => settings, Ct);
        Assert.True((await FindAsync("only-api")).GetProperty("active").GetBoolean());
        await _host.ApplyAsync(static settings => settings with { Schedules = [.. settings.Schedules, settings.Schedules[0] with { Id = "only-api" }] }, Ct);
        Assert.Equal("settings", Text(await FindAsync("only-api"), "origin"));

        async Task FireAsync(string schedule)
        {
            await using var scope = _host.Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<RunCommands>().StartScheduledAsync(TestData.Shop, schedule, DateTimeOffset.UtcNow, Ct);
            await _host.WorkAsync(Ct);
        }
    }

    [Fact]
    public async Task Should_Show_The_Next_Moments_When_An_Expression_Is_Tried()
    {
        var valid = await PreviewAsync(Night, "Europe/Madrid");
        Assert.Equal((5, true, true, false), Summary(valid));
        Assert.Equal((0, false, true, false), Summary(await PreviewAsync("nonsense", "Europe/Madrid")));
        Assert.Equal((0, true, false, false), Summary(await PreviewAsync(Night, "Europe/Atlantis")));
        Assert.True((await PreviewAsync("0 0/5 * * * ?", "Etc/UTC")).GetProperty("tooOften").GetBoolean());
        Assert.Equal(1, (await GetAsync("viewer", Schedules)).GetArrayLength());

        Task<JsonElement> PreviewAsync(string cron, string zone) =>
            GetAsync("viewer", $"{Schedules}/preview?cron={Uri.EscapeDataString(cron)}&timeZone={Uri.EscapeDataString(zone)}");

        static (int, bool, bool, bool) Summary(JsonElement item) => (
            item.GetProperty("next").GetArrayLength(), item.GetProperty("cronValid").GetBoolean(), item.GetProperty("timeZoneValid").GetBoolean(), item.GetProperty("tooOften").GetBoolean());
    }

    /// <summary>Roles in the order viewer, reviewer, operator, api-only (a part of the workspace), stranger (another workspace), admin.</summary>
    [Theory]
    [InlineData("GET", "/workspaces/shop/schedules", "200 200 200 200 404 200")]
    [InlineData("PUT", "/workspaces/shop/schedules/weekly", "403 403 200 403 404 412")]
    [InlineData("POST", "/providers/codex/update", "403 403 403 403 202 202")]
    [InlineData("POST", "/providers/codex/rollback", "403 403 403 403 200 200")]
    [InlineData("GET", "/workspaces/shop/settings", "200 200 200 200 404 200")]
    [InlineData("GET", "/workspaces/shop/connections", "403 403 403 403 404 200")]
    [InlineData("POST", "/workspaces/shop/connections/unknown/probe", "403 403 403 403 404 404")]
    [InlineData("GET", "/system/state", "403 403 200 200 200 200")]
    [InlineData("GET", "/system/access", "403 403 403 403 200 200")]
    [InlineData("GET", "/system/audit-trail", "403 403 403 403 200 200")]
    public async Task Should_Check_The_Role_When_Something_Is_Managed(string method, string path, string expected)
    {
        List<int> actual = [];
        foreach (var name in (string[])["viewer", "reviewer", "operator", "api-only", "stranger", "admin"])
        {
            using var client = _host.Client(name);
            object? body = method == "PUT" ? Schedule() : path.EndsWith("/update", StringComparison.Ordinal) ? new { } : null;
            using var response = await AuditHost.SendAsync(client, new HttpMethod(method), Api + path, body, "matrix", Ct);
            actual.Add((int)response.StatusCode);
        }

        Assert.Equal(expected, string.Join(' ', actual));
        using var anonymous = _host.ClientWithToken("wrong");
        using var refused = await AuditHost.SendAsync(anonymous, new HttpMethod(method), Api + path, null, "matrix", Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
    }

    [Fact]
    public async Task Should_Ask_The_Executor_Once_When_The_Same_Update_Is_Repeated()
    {
        using var client = _host.Client("admin");
        for (var i = 0; i < 2; i++)
        {
            using var response = await AuditHost.PostAsync(client, Api + "/providers/codex/update", new { version = "0.181.0" }, "same", Ct);
            Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        }

        await SendAsync("admin", HttpMethod.Post, Api + "/providers/claude/rollback");
        Assert.Equal(["update codex 0.181.0", "rollback claude"], _versions.Asked);

        _versions.Refusal = "Nothing to return to.";
        using var refused = await AuditHost.PostAsync(client, Api + "/providers/codex/rollback", null, "refused", Ct);
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Contains("Nothing to return to.", await refused.Content.ReadAsStringAsync(Ct));
        using var unknown = await AuditHost.PostAsync(client, Api + "/providers/other/rollback", null, "unknown", Ct);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
    }

    [Fact]
    public async Task Should_Say_What_A_Provider_Cannot_Do_Before_Somebody_Enables_It()
    {
        var providers = (await GetAsync("viewer", Api + "/providers")).EnumerateArray().ToDictionary(static item => Text(item, "id")!);

        Assert.Equal(["claude", "codex", "fake", "modelserver", "opencode"], providers.Keys.Order());
        var server = providers["modelserver"];
        Assert.False(server.GetProperty("enabled").GetBoolean());
        Assert.Equal("api", Text(server, "kind"));
        Assert.Equal(
            ["modelRequired", "schemaNotGuaranteed", "usageNotGuaranteed", "truncationNotReported", "noUpdates"], server.GetProperty("gaps").EnumerateArray().Select(static item => item.GetString()));
        Assert.Empty(providers["fake"].GetProperty("gaps").EnumerateArray());
    }

    [Fact]
    public async Task Should_Show_The_Newest_Missed_Moments_For_A_Week_When_A_Schedule_Was_Not_Kept()
    {
        var now = DateTimeOffset.UtcNow;
        Assert.Equal(JsonValueKind.Null, (await MissedAsync()).ValueKind);

        await MarkAsync(now.AddDays(-8), 2);
        Assert.Equal(JsonValueKind.Null, (await MissedAsync()).ValueKind);
        await MarkAsync(now.AddHours(-1), 3);
        await MarkAsync(now.AddHours(-2), 9);

        var missed = await MissedAsync();
        Assert.Equal((3, "queueFull"), (missed.GetProperty("count").GetInt32(), missed.GetProperty("reason").GetString()));

        async Task MarkAsync(DateTimeOffset last, int count)
        {
            await using var scope = _host.Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<IScheduleStore>().MarkMissedAsync(WorkspaceId.Parse("shop"), "nightly", last, count, MissedReason.QueueFull, Ct);
        }

        async Task<JsonElement> MissedAsync() => (await GetAsync("viewer", Api + "/workspaces/shop/schedules")).EnumerateArray()
            .Single(static item => item.GetProperty("schedule").GetProperty("id").GetString() == "nightly").GetProperty("missed");
    }

    [Fact]
    public async Task Should_Say_What_Is_Not_Known_When_The_Use_Of_Today_Is_Shown()
    {
        await _host.RunAsync(Ct);

        var fake = Provider(await GetAsync("admin", Api + "/providers")).GetProperty("today");
        Assert.True(fake.GetProperty("calls").GetInt32() > 0);
        Assert.InRange(fake.GetProperty("callsWithoutUsage").GetInt32(), 0, fake.GetProperty("calls").GetInt32());
        // The numbers cover all workspaces, so others do not see them.
        // Whoever starts audits has to know what is left. The others do not.
        Assert.Equal(JsonValueKind.Object, Provider(await GetAsync("operator", Api + "/providers")).GetProperty("today").ValueKind);
        Assert.Equal(JsonValueKind.Null, Provider(await GetAsync("viewer", Api + "/providers")).GetProperty("today").ValueKind);

        static JsonElement Provider(JsonElement list) => list.EnumerateArray().First(static item => Text(item, "id") == "fake");
    }

    [Fact]
    public async Task Should_Show_The_State_And_The_Audit_Trail_When_Commands_Were_Accepted_And_Refused()
    {
        var run = await _host.RunAsync(Ct);
        using (var viewer = _host.Client("viewer"))
        {
            using var denied = await AuditHost.PostAsync(viewer, AuditHost.Runs, new { mode = "full" }, "denied", Ct);
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        }

        await SendAsync("admin", HttpMethod.Post, Api + "/providers/codex/update", new { });

        var state = await GetAsync("admin", Api + "/system/state");
        Assert.True(state.GetProperty("schema").GetProperty("current").GetBoolean());
        Assert.Equal((0, 0, 0), (Number(state, "queue", "waiting"), Number(state, "queue", "running"), Number(state, "queue", "lost")));
        Assert.True(Number(state, "storage", "artifacts") > 0 && Number(state, "storage", "bytes") > 0 && Number(state, "storage", "freeBytes") > 0);
        Assert.False(state.GetProperty("scheduler").GetProperty("late").GetBoolean());

        var trail = (await GetAsync("admin", Api + "/system/audit-trail")).GetProperty("items").EnumerateArray().ToList();
        Assert.Equal(
            ["admin provider.update provider:codex accepted", "viewer run.start shop denied", "operator run.start shop accepted"],
            trail.Select(static item => $"{Text(item, "actor")} {Text(item, "command")} {Text(item, "subject")} {Text(item, "outcome")}"));
        Assert.Equal(1, await CountAsync("admin", "?outcome=denied"));
        Assert.Equal(2, await CountAsync("admin", "?command=run.start&channel=rest"));
        Assert.Equal(1, await CountAsync("admin", "?actor=oper"));
        Assert.Equal((3, 0), (await CountAsync("admin", $"?from={DateTimeOffset.UtcNow.AddHours(-1):O}".Replace("+", "%2B", StringComparison.Ordinal)), await CountAsync("admin", "?to=2020-01-01T00:00:00Z")));
        // An accepted command leads to what it has made, a refused one has made nothing.
        Assert.Equal(("full", run), (Text(trail[2], "detail"), Text(trail[2], "reference")));
        Assert.Equal(("full", JsonValueKind.Null), (Text(trail[1], "detail"), trail[1].GetProperty("reference").ValueKind));
        var first = await GetAsync("admin", Api + "/system/audit-trail?limit=2");
        Assert.Equal(1, await CountAsync("admin", $"?limit=2&cursor={Text(first, "nextCursor")}"));
        // An administrator of another workspace sees only the installation.
        Assert.Equal(1, await CountAsync("stranger", string.Empty));

        async Task<int> CountAsync(string name, string query) => (await GetAsync(name, Api + "/system/audit-trail" + query)).GetProperty("items").GetArrayLength();
        static long Number(JsonElement item, string part, string name) => item.GetProperty(part).GetProperty(name).GetInt64();
    }

    [Fact]
    public async Task Should_Show_Who_Has_Access_Without_Anything_Secret()
    {
        using var client = _host.Client("admin");
        var text = await client.GetStringAsync(Api + "/system/access", Ct);
        using var access = JsonDocument.Parse(text);

        Assert.Equal(
            ["viewer", "reviewer", "operator", "api-only", "admin"],
            access.RootElement.GetProperty("principals").EnumerateArray().Select(static item => Text(item, "name")));
        Assert.DoesNotContain("sha256", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotMatch("[0-9a-f]{64}", text);
        Assert.False(access.RootElement.GetProperty("mcp").GetProperty("allowWriteTools").GetBoolean());
    }

    [Fact]
    public async Task Should_Stop_Asking_A_Server_When_An_Administrator_Suspends_It()
    {
        await using var secrets = new Secrets();
        ConcurrentQueue<string?> credentials = [];
        await using var server = SchemaServer.SchemaServer.Create(
            ["--urls", "http://127.0.0.1:0", "--environment", "Production", "--Logging:LogLevel:Default", "None"], SchemaServerMode.Normal, credentials);
        await server.StartAsync(Ct);
        var url = server.Urls.Single() + "/mcp";
        await _host.DisposeAsync();
        _host = await CreateAsync(("Context:PrivateHosts:0", new Uri(url).Authority), ("Context:SecretsDirectory", secrets.Directory.Path));
        var catalog = new ContextServerSettings { Id = "schema-catalog", Enabled = true, Url = url, CredentialsRef = SecretRef.Parse("secret:schema-catalog") };
        await _host.ApplyAsync(settings => settings with { ContextServers = [catalog] }, Ct);

        var offered = (await SendAsync("admin", HttpMethod.Post, Connections + "/schema-catalog/probe")).GetProperty("offered").EnumerateArray().ToList();
        Assert.Equal(["none", "none"], offered.Select(static item => Text(item, "approval")));
        var tool = offered.Single(static item => item.GetProperty("isTool").GetBoolean());
        ContextCapabilitySettings approved = new() { Tool = Text(tool, "name"), Digest = Text(tool, "digest")!, Arguments = new Dictionary<string, string> { ["contract"] = "{contract}" } };
        ContextCapabilitySettings old = approved with { Tool = "gone" };
        await ApproveAsync(approved with { Digest = new string('a', approved.Digest.Length) }, old);
        Assert.Equal(["missing", "changed", "none"], await ApprovalsAsync());
        await ApproveAsync(approved);

        await _host.RunAsync(Ct);
        var shown = Assert.Single((await GetAsync("admin", Connections)).EnumerateArray());
        Assert.True(shown.GetProperty("calls").GetProperty("received").GetInt32() > 0);
        Assert.True(shown.GetProperty("hasCredential").GetBoolean());
        Assert.DoesNotContain("secret:", shown.GetRawText());
        Assert.DoesNotContain("synthetic-outgoing", shown.GetRawText());

        // The run exists and its approval is in its settings. The decision still counts.
        using var client = _host.Client("operator");
        using var started = await AuditHost.PostAsync(client, AuditHost.Runs, new { mode = "full" }, "suspended", Ct);
        await SendAsync("admin", HttpMethod.Post, Connections + "/schema-catalog/suspend", new { suspended = true, expectedVersion = 0 });
        credentials.Clear();
        await _host.WorkAsync(Ct);
        Assert.Empty(credentials);
        var denied = Assert.Single((await GetAsync("admin", Connections)).EnumerateArray());
        Assert.True(denied.GetProperty("suspended").GetBoolean() && denied.GetProperty("calls").GetProperty("denied").GetInt32() > 0);

        using var admin = _host.Client("admin");
        using var stale = await AuditHost.PostAsync(admin, Connections + "/schema-catalog/suspend", new { suspended = false, expectedVersion = 0 }, "stale", Ct);
        Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);
        await SendAsync("admin", HttpMethod.Post, Connections + "/schema-catalog/suspend", new { suspended = false, expectedVersion = 1 });
        await server.StopAsync(Ct);
        var probe = await SendAsync("admin", HttpMethod.Post, Connections + "/schema-catalog/probe");
        Assert.NotNull(Text(probe, "problem"));

        Task ApproveAsync(params ContextCapabilitySettings[] capabilities) =>
            _host.ApplyAsync(settings => settings with { ContextServers = [catalog with { Capabilities = capabilities }] }, Ct);
        async Task<IEnumerable<string?>> ApprovalsAsync() =>
            (await SendAsync("admin", HttpMethod.Post, Connections + "/schema-catalog/probe")).GetProperty("offered").EnumerateArray().Select(static item => Text(item, "approval"));
    }

    private static string? Text(JsonElement item, string name) => item.GetProperty(name).GetString();

    private static object Schedule(string cron = Night, string timeZone = "Europe/Madrid", string? group = null, string[]? repositories = null, long? expectedVersion = null) =>
        new { mode = RunMode.Full, cron, timeZone, group, repositories = repositories ?? [], expectedVersion };

    private Task<AuditHost> CreateAsync(params (string Key, string Value)[] settings) =>
        AuditHost.CreateAsync(postgres, services => services.Replace(ServiceDescriptor.Singleton<IAgentVersions>(_versions)), Ct, settings);

    private async Task<JsonElement> DetailsAsync(string id) =>
        (await GetAsync("viewer", Schedules)).EnumerateArray().Single(item => Text(item.GetProperty("schedule"), "id") == id);

    private async Task<JsonElement> FindAsync(string id) => (await DetailsAsync(id)).GetProperty("schedule");

    private async Task<JsonElement> GetAsync(string name, string path)
    {
        using var client = _host.Client(name);
        return await client.GetFromJsonAsync<JsonElement>(path, Ct);
    }

    private async Task<JsonElement> SendAsync(string name, HttpMethod method, string path, object? body = null)
    {
        using var client = _host.Client(name);
        using var response = await AuditHost.SendAsync(client, method, path, body, Guid.NewGuid().ToString(), Ct);
        Assert.True(response.IsSuccessStatusCode, $"{path}: {response.StatusCode} {await response.Content.ReadAsStringAsync(Ct)}");
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    private sealed class RecordingVersions : IAgentVersions
    {
        public List<string> Asked { get; } = [];

        public string? Refusal { get; set; }

        public Task UpdateAsync(string provider, string? version, CancellationToken ct) => RecordAsync($"update {provider} {version}");

        public Task RollBackAsync(string provider, CancellationToken ct) => RecordAsync($"rollback {provider}");

        private Task RecordAsync(string text)
        {
            if (Refusal is not null)
            {
                throw new AgentVersionException(Refusal);
            }

            Asked.Add(text);
            return Task.CompletedTask;
        }
    }

    private sealed class Secrets : IAsyncDisposable
    {
        public Secrets() => File.WriteAllText(Directory.Combine("schema-catalog"), "synthetic-outgoing\n");

        public TemporaryDirectory Directory { get; } = new();

        public ValueTask DisposeAsync()
        {
            Directory.Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
