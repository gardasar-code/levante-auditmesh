using System.Diagnostics;
using System.Net;
using System.Text;
using Aspire.Hosting;
using Aspire.Hosting.Testing;
using Levante.AuditMesh.AppHost;
using ModelContextProtocol.Client;

namespace Levante.AuditMesh.Tests.Aspire;

public sealed class TopologyTests(TopologyFixture topology)
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    [Theory]
    [InlineData(ResourceNames.Host)]
    [InlineData(ResourceNames.Portal)]
    public async Task Should_Be_Live_And_Ready_When_The_Topology_Started(string resource)
    {
        using var client = topology.App.CreateHttpClient(resource, "http");
        var ct = TestContext.Current.CancellationToken;

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health/live", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health/ready", ct)).StatusCode);
    }

    [Fact]
    public async Task Should_Share_One_Trace_When_The_Portal_Calls_The_API()
    {
        using var timeout = StartTimeout();
        using var client = topology.App.CreateHttpClient(ResourceNames.Portal, "http");
        var trace = ActivityTraceId.CreateRandom();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/");
        request.Headers.Add("traceparent", $"00-{trace}-{ActivitySpanId.CreateRandom()}-01");

        using var response = await client.SendAsync(request, timeout.Token);

        Assert.Contains("API version", await response.Content.ReadAsStringAsync(timeout.Token), StringComparison.Ordinal);
        var id = Convert.FromHexString(trace.ToHexString());
        await topology.Traces.WaitForAsync(timeout.Token, id, Encoding.UTF8.GetBytes(ResourceNames.Portal));
        await topology.Traces.WaitForAsync(timeout.Token, id, Encoding.UTF8.GetBytes("/api/v1/system"));
    }

    [Fact]
    public async Task Should_Answer_A_Tool_Call_When_An_MCP_Client_Connects()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var client = await McpClient.CreateAsync(
            new HttpClientTransport(new HttpClientTransportOptions
            {
                Endpoint = new Uri(topology.App.GetEndpoint(ResourceNames.Host, "http"), "/mcp"),
                TransportMode = HttpTransportMode.StreamableHttp,
                AdditionalHeaders = new Dictionary<string, string>
                {
                    ["Authorization"] = $"Bearer {await topology.GetAccessTokenAsync(ct)}",
                },
            }),
            cancellationToken: ct);

        var tool = Assert.Single(await client.ListToolsAsync(cancellationToken: ct));
        var result = await tool.CallAsync(cancellationToken: ct);

        Assert.Equal("get_product_info", tool.Name);
        Assert.NotEqual(true, result.IsError);
        Assert.Contains("Levante.AuditMesh", result.StructuredContent?.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Should_Stay_Live_But_Not_Ready_When_The_Database_Stops()
    {
        using var timeout = StartTimeout();
        using var client = topology.App.CreateHttpClient(ResourceNames.Host, "http");

        try
        {
            await ExecuteAsync(ResourceNames.Postgres, "stop", timeout.Token);
            await WaitForReadyAsync(client, HttpStatusCode.ServiceUnavailable, timeout.Token);

            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health/live", timeout.Token)).StatusCode);
        }
        finally
        {
            await ExecuteAsync(ResourceNames.Postgres, "start", timeout.Token);
            await topology.App.ResourceNotifications.WaitForResourceHealthyAsync(ResourceNames.Postgres, timeout.Token);
            // The development topology has no volume, so the new container is empty.
            await ExecuteAsync(ResourceNames.Migrations, "start", timeout.Token);
            await WaitForReadyAsync(client, HttpStatusCode.OK, timeout.Token);
        }
    }

    private async Task ExecuteAsync(string resource, string command, CancellationToken ct)
    {
        var result = await topology.App.ResourceCommands.ExecuteCommandAsync(resource, command, ct);
        Assert.True(result.Success, result.Message);
    }

    private static async Task WaitForReadyAsync(HttpClient client, HttpStatusCode expected, CancellationToken ct)
    {
        while ((await client.GetAsync("/health/ready", ct)).StatusCode != expected)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(250), ct);
        }
    }

    private static CancellationTokenSource StartTimeout()
    {
        var source = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        source.CancelAfter(Timeout);
        return source;
    }
}
