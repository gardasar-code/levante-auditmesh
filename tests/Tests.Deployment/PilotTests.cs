using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Levante.AuditMesh.Tests.Fixtures;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Levante.AuditMesh.Tests.Deployment;

/// <summary>
/// The way of a pilot in one story, on an installation with three connected repositories: the first audit, the next one, a decision, a
/// correction, a planned audit. The steps are in docs/operations/pilot.md. Only the fake agent works.
/// </summary>
public sealed class PilotTests
{
    private const string Findings = "/api/v1/workspaces/main/findings";

    private static readonly string[] Repositories = ["orders-api", "orders-web", "orders-worker"];

    [Fact]
    public async Task Should_Follow_The_Code_Without_Duplicates_When_A_Pilot_Is_Run()
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(5));
        var ct = timeout.Token;
        await using var installation = await Installation.CreateAsync(Images.New, ct);
        Dictionary<string, IReadOnlyDictionary<string, string>> commits = [];
        foreach (var repository in Repositories)
        {
            commits[repository] = await SyntheticRepository.CreateAsync(repository, installation.Combine($"sources/{repository}"), ct);
        }

        await MoveAsync("orders-api", "guest-orders");
        await MoveAsync("orders-web", "baseline");
        await DescribeAsync(installation, schedule: false, ct);
        await installation.StartAsync(ct);
        using var api = installation.CreateApiClient();
        using var portal = await installation.SignInAsync(ct);
        await using var mcp = await ConnectAsync(installation, api, ct);

        // The first audit finds the known defects, one of them between two repositories in exact commits.
        var first = await installation.AuditAsync("full", Repositories, ct);
        var report = await Installation.ReadAsync(api, $"{Installation.Runs}/{first}/report", ct);
        var contract = report["findings"]!.AsArray().Single(static item => Rule(item!["finding"]!) == "contract.response-nullability")!;
        Assert.Equal(
            [("orders-api", commits["orders-api"]["guest-orders"]), ("orders-web", commits["orders-web"]["baseline"])],
            contract["statement"]!["places"]!.AsArray().Select(static item => (Installation.Text(item!, "repository"), Installation.Text(item!, "commit"))).Order());
        Assert.Null(report["incomplete"]);
        var known = await ListAsync();
        Assert.Equal(["contract.response-nullability", "reliability.cancellation", "reliability.lost-update", "reliability.stale-response"], known.Select(static item => item.Rule).Order());

        // Nothing changed: nothing new and nothing closed.
        await installation.AuditAsync("incremental", Repositories, ct);
        Assert.Equal(known.Select(static item => (item.Id, item.Status)), (await ListAsync()).Select(static item => (item.Id, item.Status)));

        // A person decides in the portal.
        var accepted = known.Single(static item => item.Rule == "reliability.cancellation");
        using (var decision = new HttpRequestMessage(HttpMethod.Post, $"{Findings}/{accepted.Id}/triage")
        {
            Content = JsonContent.Create(new { status = "acceptedRisk", reason = "Exports are short in this pilot.", expectedVersion = accepted.Version, expiresAt = DateTimeOffset.UtcNow.AddDays(30) }),
            Headers = { { "Idempotency-Key", "pilot-decision" } },
        })
        {
            using var answer = await portal.SendAsync(decision, ct);
            Assert.True(answer.StatusCode == HttpStatusCode.OK, await answer.Content.ReadAsStringAsync(ct));
        }

        // The correction closes one finding and no other.
        await MoveAsync("orders-api", "stock-lock");
        await installation.AuditAsync("incremental", Repositories, ct);
        Assert.Equal(
            [("contract.response-nullability", "open"), ("reliability.cancellation", "acceptedRisk"), ("reliability.lost-update", "resolved"), ("reliability.stale-response", "open")],
            (await ListAsync()).Select(static item => (item.Rule, item.Status)).Order());

        // The defect comes back in a planned audit nobody asked for.
        await MoveAsync("orders-api", "stock-regression");
        var before = await DescribeSourcesAsync();
        await DescribeAsync(installation, schedule: true, ct);
        (await installation.ComposeAsync(ct, "restart", "host")).Succeeded();
        await installation.StartAsync(ct);
        while (!(await ListAsync()).Exists(static item => item is { Rule: "reliability.lost-update", Status: "regressed" }))
        {
            await Task.Delay(TimeSpan.FromSeconds(1), ct);
        }

        var planned = (await Installation.ReadAsync(api, Installation.Runs, ct))["items"]!.AsArray().First(static item => Installation.Text(item!, "trigger") == "schedule")!;
        Assert.Equal("often", Installation.Text(planned, "scheduleId"));
        // Every way of asking gives the same answer, and there are still four defects.
        var final = await ListAsync();
        Assert.Equal(known.Select(static item => item.Id).Order(), final.Select(static item => item.Id).Order());
        Assert.Equal(before, await DescribeSourcesAsync());

        Task MoveAsync(string repository, string commit) =>
            SyntheticRepository.GitAsync(installation.Combine($"sources/{repository}"), ct, "reset", "--quiet", "--hard", commits[repository][commit]);

        // Asks the API, the portal and MCP, and requires that they agree.
        async Task<List<Item>> ListAsync()
        {
            while (true)
            {
                var direct = Read(await Installation.ReadAsync(api, Findings, ct));
                var shown = Read(await Installation.ReadAsync(portal, Findings, ct));
                var result = await mcp.CallToolAsync("list_findings", new Dictionary<string, object?> { ["workspace"] = "main" }, cancellationToken: ct);
                Assert.NotEqual(true, result.IsError);
                var told = Read(JsonNode.Parse(Assert.IsType<TextContentBlock>(result.Content[0]).Text)!);
                // A planned audit can end between two questions.
                if (direct.SequenceEqual(Read(await Installation.ReadAsync(api, Findings, ct))))
                {
                    Assert.Equal(direct, shown);
                    Assert.Equal(direct, told);
                    return direct;
                }
            }
        }

        async Task<string> DescribeSourcesAsync()
        {
            var text = string.Empty;
            foreach (var repository in Repositories)
            {
                var path = installation.Combine($"sources/{repository}");
                text += await SyntheticRepository.GitAsync(path, ct, "for-each-ref") + await SyntheticRepository.GitAsync(path, ct, "rev-parse", "HEAD") + await SyntheticRepository.GitAsync(path, ct, "status", "--porcelain", "--ignored");
            }

            return text;
        }
    }

    private static List<Item> Read(JsonNode page) =>
        [.. page["items"]!.AsArray().Select(static item => new Item(Installation.Text(item!, "id"), Rule(item!), Installation.Text(item!, "status"), (long)item!["version"]!))];

    private static string Rule(JsonNode finding) => Installation.Text(finding, "rule");

    /// <summary>Tools that change something are off, so this client can only read.</summary>
    private static async Task<McpClient> ConnectAsync(Installation installation, HttpClient api, CancellationToken ct) => await McpClient.CreateAsync(
        new HttpClientTransport(new HttpClientTransportOptions
        {
            Endpoint = new Uri(api.BaseAddress!, "/mcp"),
            TransportMode = HttpTransportMode.StreamableHttp,
            AdditionalHeaders = new Dictionary<string, string> { ["Authorization"] = $"Bearer {installation.Token}" },
        }),
        cancellationToken: ct);

    private static Task DescribeAsync(Installation installation, bool schedule, CancellationToken ct) => File.WriteAllTextAsync(
        installation.Combine("config/auditmesh.yaml"),
        $$"""
        schemaVersion: 1
        workspaces:
          - id: main
            provider: fake
            repositories:
              - { id: orders-api, source: { kind: local, path: /sources/orders-api } }
              - { id: orders-web, source: { kind: local, path: /sources/orders-web } }
              - { id: orders-worker, source: { kind: local, path: /sources/orders-worker } }
            relationships:
              - { provider: orders-api, consumer: orders-web, type: http, contract: orders }
              - { provider: orders-api, consumer: orders-worker, type: nuget, contract: Synthetic.Orders.Contracts }
            schedules: {{(schedule ? "[{ id: often, cron: '0/10 * * * * ?', mode: incremental }]" : "[]")}}

        """,
        ct);

    private sealed record Item(string Id, string Rule, string Status, long Version);
}
