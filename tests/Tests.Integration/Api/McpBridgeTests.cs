using System.IO.Pipelines;
using Levante.AuditMesh.Host.Mcp;
using Levante.AuditMesh.Tests.Integration.Persistence;
using Microsoft.Extensions.Logging.Abstractions;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Levante.AuditMesh.Tests.Integration.Api;

/// <summary>What a client is offered, over HTTP and through the bridge for clients that start a process.</summary>
public sealed class McpBridgeTests(PostgresFixture postgres) : IAsyncLifetime
{
    private AuditHost _host = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => _host = await AuditHost.CreateAsync(postgres, Ct);

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    [Theory]
    [InlineData("2025-06-18")]
    [InlineData("2025-11-25")]
    [InlineData("2026-07-28")]
    public async Task Should_Offer_The_Same_When_The_Client_Comes_Through_The_Bridge(string revision)
    {
        var (input, output) = (new Pipe(), new Pipe());
        using var http = _host.Client("none");
        http.DefaultRequestHeaders.Authorization = null;
        await using var server = new StreamServerTransport(input.Reader.AsStream(), output.Writer.AsStream(), "bridge", NullLoggerFactory.Instance);
        var pump = StdioBridge.PumpAsync(server, new Uri("http://localhost/mcp"), "synthetic-viewer", http, NullLoggerFactory.Instance, Ct);
        var options = new McpClientOptions { ProtocolVersion = revision };
        await using (var client = await McpClient.CreateAsync(new StreamClientTransport(input.Writer.AsStream(), output.Reader.AsStream()), options, cancellationToken: Ct))
        {
            await using var direct = await _host.ConnectAsync("viewer", Ct, options);

            Assert.Equal((revision, revision), (client.NegotiatedProtocolVersion, direct.NegotiatedProtocolVersion));
            Assert.Equal(
                (await direct.ListToolsAsync(cancellationToken: Ct)).Select(static item => item.Name).Order(),
                (await client.ListToolsAsync(cancellationToken: Ct)).Select(static item => item.Name).Order());
            var results = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => client.CallToolAsync("list_workspaces", cancellationToken: Ct).AsTask()));
            Assert.All(results, static item => Assert.Equal("shop", item.StructuredContent!.Value.GetProperty("workspaces")[0].GetProperty("id").GetString()));
            Assert.Single((await client.ReadResourceAsync("auditmesh://workspaces/shop", cancellationToken: Ct)).Contents);
        }

        await input.Writer.CompleteAsync();
        await pump.WaitAsync(TimeSpan.FromSeconds(10), Ct);
    }

    [Fact]
    public async Task Should_Answer_With_An_Error_When_The_Token_Is_Wrong()
    {
        var (input, output) = (new Pipe(), new Pipe());
        using var http = _host.Client("none");
        http.DefaultRequestHeaders.Authorization = null;
        await using var server = new StreamServerTransport(input.Reader.AsStream(), output.Writer.AsStream(), "bridge", NullLoggerFactory.Instance);
        var pump = StdioBridge.PumpAsync(server, new Uri("http://localhost/mcp"), "wrong", http, NullLoggerFactory.Instance, Ct);

        var failure = await Assert.ThrowsAnyAsync<McpException>(
            () => McpClient.CreateAsync(new StreamClientTransport(input.Writer.AsStream(), output.Reader.AsStream()), new McpClientOptions { ProtocolVersion = "2025-11-25" }, cancellationToken: Ct));

        Assert.Contains("refused the request", failure.Message);
        await input.Writer.CompleteAsync();
        await pump.WaitAsync(TimeSpan.FromSeconds(10), Ct);
    }

    [Theory]
    [InlineData("https://audit.example.com/mcp", true)]
    [InlineData("http://127.0.0.1:8080/mcp", true)]
    [InlineData("http://host.docker.internal:8080/mcp", true)]
    [InlineData("http://audit.example.com/mcp", false)]
    [InlineData("https://name:word@audit.example.com/mcp", false)]
    [InlineData("file:///mcp", false)]
    [InlineData("mcp", false)]
    public void Should_Not_Send_The_Token_When_The_Address_Is_Open(string address, bool accepted) => Assert.Equal(accepted, StdioBridge.ReadAddress(address) is not null);

    [Theory]
    [InlineData("2025-11-25")]
    [InlineData("2026-07-28")]
    public async Task Should_Not_Promise_What_It_Does_Not_Do_When_A_Client_Asks_For_Capabilities(string revision)
    {
        await using var client = await _host.ConnectAsync("viewer", Ct, new McpClientOptions { ProtocolVersion = revision });

        var offered = client.ServerCapabilities;

        Assert.True(offered is { Tools: not null, Resources: not null, Prompts: not null, Completions: not null, Experimental: null });
        Assert.True(offered.Extensions is null or { Count: 0 });
        Assert.True(offered.Tools.ListChanged != true && offered.Prompts.ListChanged != true && offered.Resources is { ListChanged: not true, Subscribe: not true });
    }

    [Fact]
    public async Task Should_Propose_Only_Visible_Ids_When_The_Client_Completes_An_Argument()
    {
        var run = await _host.RunAsync(Ct);
        await using var client = await _host.ConnectAsync("viewer", Ct);
        await using var limited = await _host.ConnectAsync("api-only", Ct);
        await using var stranger = await _host.ConnectAsync("stranger", Ct);
        var prompt = new PromptReference { Name = "inspect_contract_impact" };
        var resource = new ResourceTemplateReference { Uri = "auditmesh://workspaces/{workspace}/findings/{finding}" };

        Assert.Equal(["shop"], await CompleteAsync(client, prompt, "workspace", "sh"));
        Assert.Empty(await CompleteAsync(stranger, prompt, "workspace", string.Empty));
        Assert.Equal(["orders-web", "orders-worker"], (await CompleteAsync(client, prompt, "repository", "orders-w", "shop")).Order());
        Assert.Equal(["orders-api"], await CompleteAsync(limited, prompt, "repository", string.Empty, "shop"));
        Assert.Equal([run], await CompleteAsync(client, prompt, "run", run[..8], "shop"));
        Assert.True((await CompleteAsync(client, resource, "finding", string.Empty, "shop")).Count > (await CompleteAsync(limited, resource, "finding", string.Empty, "shop")).Count);
        foreach (var workspace in (string?[])["shop", "Not an id", null])
        {
            Assert.Empty(await CompleteAsync(stranger, resource, "finding", string.Empty, workspace));
        }
    }

    private static async Task<IList<string>> CompleteAsync(McpClient client, Reference reference, string name, string value, string? workspace = null) => (await client.CompleteAsync(
        new CompleteRequestParams
        {
            Ref = reference,
            Argument = new Argument { Name = name, Value = value },
            Context = workspace is null ? null : new CompleteContext { Arguments = new Dictionary<string, string> { ["workspace"] = workspace } },
        },
        Ct)).Completion.Values;
}
