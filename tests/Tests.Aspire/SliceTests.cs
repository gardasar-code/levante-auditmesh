using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Testing;
using Levante.AuditMesh.AppHost;
using Levante.AuditMesh.Tests.Fixtures;
using ModelContextProtocol.Client;

namespace Levante.AuditMesh.Tests.Aspire;

/// <summary>
/// The first complete path from outside: synthetic repositories, queue, fake agent and check, external context, report, and the same
/// answer at every door. It shows that the parts fit together, not that AuditMesh finds defects: the fake agent knows its patterns.
/// </summary>
public sealed class SliceTests(TopologyFixture topology)
{
    private const string Runs = TopologyFixture.Workspace + "/runs";
    private const string Findings = TopologyFixture.Workspace + "/findings";

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(90);
    private static readonly string[] Final = ["succeeded", "partial", "failed", "cancelled"];

    [Fact]
    public async Task Should_Prove_The_Known_Defects_At_Fixed_Commits_When_An_Audit_Is_Started()
    {
        using var timeout = StartTimeout();
        var ct = timeout.Token;
        using var client = await topology.CreateApiClientAsync(ResourceNames.AccessToken, ct);

        var run = await FinishAsync(client, await StartAsync(client, ct), ct);

        Assert.Equal("succeeded", Text(run["run"]!, "status"));
        var labels = FixtureLabels.Load();
        var commits = run["snapshots"]!.AsArray().ToDictionary(static item => Text(item!, "repository"), static item => Text(item!, "commit"));
        Assert.Equal(
            [("orders-api", labels.Commits["orders-api"]["guest-orders"]), ("orders-web", labels.Commits["orders-web"]["baseline"]), ("orders-worker", labels.Commits["orders-worker"]["baseline"])],
            commits.OrderBy(static item => item.Key, StringComparer.Ordinal).Select(static item => (item.Key, item.Value)));

        var id = Text(run["run"]!, "id");
        var report = await ReadAsync(client, $"{Runs}/{id}/report", ct);
        var places = report["findings"]!.AsArray()
            .SelectMany(static item => item!["statement"]!["places"]!.AsArray().Select(place => (Rule: Text(item["finding"]!, "rule"), Place: place!)))
            .ToList();
        Assert.All(places, item => Assert.Equal(commits[Text(item.Place, "repository")], Text(item.Place, "commit")));
        foreach (var name in (string[])["contract-nullability", "stock-race", "export-ignores-cancellation", "search-out-of-order"])
        {
            // A document explains the defect, but only code proves it.
            Assert.All(labels[name].Anchors.Where(static anchor => !anchor.Path.EndsWith(".md", StringComparison.Ordinal)), anchor => Assert.Contains(places, item => item.Rule == labels[name].Rule && Is(item.Place, anchor)));
        }

        foreach (var name in (string[])["reservation-locked", "warm-up-not-cancelable"])
        {
            Assert.DoesNotContain(places, item => item.Rule == labels[name].Rule && labels[name].Anchors.Any(anchor => Is(item.Place, anchor)));
        }

        var context = Assert.Single(report["context"]!.AsArray(), static item => Text(item!, "status") == "received");
        Assert.Equal("2.0.0", Text(context!, "serverVersion"));
        Assert.Equal(64, Text(report, "configurationHash").Length);
        Assert.Equal(0, (int)report["coverage"]!["units"]!["failed"]!);
        // No model, so nobody was paid.
        Assert.Equal(["fake"], report["usage"]!.AsArray().Select(static item => Text(item!, "provider")).Distinct());
        var units = (await ReadAsync(client, $"{Runs}/{id}/units", ct))["items"]!.AsArray();
        Assert.All(units, static unit => Assert.True((int)unit!["profileVersion"]! > 0));
    }

    [Fact]
    public async Task Should_Give_The_Same_Answer_At_Every_Door_When_One_Audit_Is_Read()
    {
        using var timeout = StartTimeout();
        var ct = timeout.Token;
        using var admin = await topology.CreateApiClientAsync(ResourceNames.AccessToken, ct);
        var id = Text((await FinishAsync(admin, await StartAsync(admin, ct), ct))["run"]!, "id");
        using var rest = await topology.CreateApiClientAsync(ResourceNames.ViewerToken, ct);
        using var portal = await SignInAsync(ct);
        await using var mcp = await ConnectAsync(ct);
        var finding = Text((await ReadAsync(rest, Findings, ct))["items"]![0]!, "id");
        Dictionary<string, object?> ofRun = new() { ["workspace"] = "demo", ["run"] = id };
        Dictionary<string, object?> ofFinding = new() { ["workspace"] = "demo", ["finding"] = finding };

        foreach (var (path, tool, arguments) in ((string, string, Dictionary<string, object?>)[])
            [($"{Runs}/{id}/report", "get_run_report", ofRun), ($"{Findings}/{finding}", "get_finding", ofFinding), ($"{Findings}/{finding}/evidence", "get_finding_evidence", ofFinding)])
        {
            var expected = await ReadAsync(rest, path, ct);

            Assert.True(JsonNode.DeepEquals(expected, await ReadAsync(portal, path, ct)), $"The portal gives another answer for {path}.");
            var answer = (await mcp.CallToolAsync(tool, arguments, cancellationToken: ct)).StructuredContent;
            Assert.True(JsonNode.DeepEquals(expected, JsonNode.Parse(answer!.Value.GetRawText())), $"MCP gives another answer for {path}.");
        }
    }

    [Fact]
    public async Task Should_Start_By_Itself_When_The_Planned_Moment_Comes()
    {
        using var timeout = StartTimeout();
        var ct = timeout.Token;
        using var client = await topology.CreateApiClientAsync(ResourceNames.AccessToken, ct);
        var known = await ScheduledAsync();
        string started;

        await topology.PauseScheduleAsync(false, ct);
        try
        {
            while ((started = (await ScheduledAsync()).Except(known).FirstOrDefault() ?? string.Empty).Length == 0)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(250), ct);
            }
        }
        finally
        {
            await topology.PauseScheduleAsync(true, ct);
        }

        var run = (await FinishAsync(client, started, ct))["run"]!;
        Assert.Equal("succeeded", Text(run, "status"));
        Assert.Equal("incremental", Text(run, "mode"));

        async Task<List<string>> ScheduledAsync() =>
            [.. (await ReadAsync(client, Runs, ct))["items"]!.AsArray().Where(static item => (string?)item!["scheduleId"] == "nightly").Select(static item => Text(item!, "id"))];
    }

    [Fact]
    public async Task Should_Finish_Every_Task_Once_When_The_Host_Is_Killed()
    {
        using var timeout = StartTimeout();
        var ct = timeout.Token;
        using var client = await topology.CreateApiClientAsync(ResourceNames.AccessToken, ct);
        await FinishAsync(client, await StartAsync(client, ct), ct);
        var before = await KnownAsync();

        using var schemas = topology.App.CreateHttpClient(ResourceNames.Schemas, "http");
        (await schemas.PostAsync("/hold", null, ct)).EnsureSuccessStatusCode();
        string id;
        try
        {
            id = await StartAsync(client, ct);
            // The planning waits for the external source: the Host dies in the middle of a task.
            while (!(await TasksAsync(id)).Exists(static task => Text(task, "stage") == "plan" && Text(task, "status") == "leased"))
            {
                await Task.Delay(TimeSpan.FromMilliseconds(50), ct);
            }

            await KillHostAsync(ct);
        }
        finally
        {
            (await schemas.PostAsync("/release", null, CancellationToken.None)).EnsureSuccessStatusCode();
        }

        await topology.ExecuteAsync(ResourceNames.Host, "start", ct);
        var run = await FinishAsync(client, id, ct);

        Assert.Equal("succeeded", Text(run["run"]!, "status"));
        var tasks = await TasksAsync(id);
        Assert.All(tasks, static task => Assert.Equal("completed", Text(task, "status")));
        Assert.Equal(tasks.Count, tasks.Select(static task => (Text(task, "stage"), Text(task, "key"))).Distinct().Count());
        Assert.Equal(2, (int)tasks.Single(static task => Text(task, "stage") == "plan")["attempts"]!);
        Assert.Equal(before, await KnownAsync());

        async Task<List<JsonNode>> TasksAsync(string run) => [.. (await ReadAsync(client, $"{Runs}/{run}/tasks?limit=200", ct))["items"]!.AsArray().Select(static item => item!)];

        async Task<List<string>> KnownAsync() => [.. (await ReadAsync(client, Findings, ct))["items"]!.AsArray().Select(static item => Text(item!, "id")).Order(StringComparer.Ordinal)];
    }

    /// <summary>Not a stop: the process gets no chance to give its tasks back.</summary>
    private async Task KillHostAsync(CancellationToken ct)
    {
        var notifications = topology.App.ResourceNotifications;
        Assert.True(notifications.TryGetCurrentState(ResourceNames.Host, out var state));
        var id = Convert.ToInt32(state.Snapshot.Properties.Single(static item => item.Name == "executable.pid").Value, System.Globalization.CultureInfo.InvariantCulture);
        using (var process = Process.GetProcessById(id))
        {
            process.Kill();
        }

        await notifications.WaitForResourceAsync(ResourceNames.Host, KnownResourceStates.TerminalStates, ct);
    }

    private static async Task<string> StartAsync(HttpClient client, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, Runs)
        {
            Content = JsonContent.Create(new { mode = "full", repositories = (string[])["orders-api", "orders-web", "orders-worker"] }),
            Headers = { { "Idempotency-Key", Guid.NewGuid().ToString() } },
        };
        using var response = await client.SendAsync(request, ct);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        return Text((await response.Content.ReadFromJsonAsync<JsonNode>(ct))!, "id");
    }

    private static async Task<JsonNode> FinishAsync(HttpClient client, string id, CancellationToken ct)
    {
        while (true)
        {
            try
            {
                var run = await ReadAsync(client, $"{Runs}/{id}", ct);
                if (Final.Contains(Text(run["run"]!, "status")))
                {
                    return run;
                }
            }
            catch (HttpRequestException)
            {
                // The Host is being started again.
            }

            await Task.Delay(TimeSpan.FromMilliseconds(100), ct);
        }
    }

    /// <summary>The way of the browser: a session in a cookie and only the address of the portal.</summary>
    private async Task<HttpClient> SignInAsync(CancellationToken ct)
    {
        var client = new HttpClient { BaseAddress = topology.App.GetEndpoint(ResourceNames.Portal, "http") };
        client.DefaultRequestHeaders.Add("Sec-Fetch-Site", "same-origin");
        using var response = await client.PostAsJsonAsync("/api/session", new { token = await topology.GetTokenAsync(ResourceNames.ViewerToken, ct) }, ct);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        return client;
    }

    private async Task<McpClient> ConnectAsync(CancellationToken ct) => await McpClient.CreateAsync(
        new HttpClientTransport(new HttpClientTransportOptions
        {
            Endpoint = new Uri(topology.App.GetEndpoint(ResourceNames.Host, "http"), "/mcp"),
            TransportMode = HttpTransportMode.StreamableHttp,
            AdditionalHeaders = new Dictionary<string, string> { ["Authorization"] = $"Bearer {await topology.GetTokenAsync(ResourceNames.ViewerToken, ct)}" },
        }),
        cancellationToken: ct);

    private static async Task<JsonNode> ReadAsync(HttpClient client, string path, CancellationToken ct) => (await client.GetFromJsonAsync<JsonNode>(path, ct))!;

    private static string Text(JsonNode node, string name) => (string?)node[name] ?? throw new JsonException($"There is no {name}.");

    /// <summary>The label marks the method. An agent can name a part of it or a line around it.</summary>
    private static bool Is(JsonNode place, FixtureAnchor anchor) =>
        Text(place, "repository") == anchor.Repository && Text(place, "path") == anchor.Path && (int)place["startLine"]! <= anchor.EndLine && (int)place["endLine"]! >= anchor.StartLine;

    private static CancellationTokenSource StartTimeout()
    {
        var source = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        source.CancelAfter(Timeout);
        return source;
    }
}
