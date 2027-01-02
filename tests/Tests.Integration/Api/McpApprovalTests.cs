using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Levante.AuditMesh.Persistence.Postgres;
using Levante.AuditMesh.Tests.Integration.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Levante.AuditMesh.Tests.Integration.Api;

/// <summary>A client asks, a person decides, and every revision of the protocol gives the same result.</summary>
public sealed class McpApprovalTests(PostgresFixture postgres) : IAsyncLifetime
{
    private const string Approvals = "/api/v1/workspaces/shop/approvals";
    private const string Newest = "2026-07-28";
    private static readonly Dictionary<string, object?> Start = new() { ["workspace"] = "shop", ["mode"] = "full", ["repositories"] = (string[])["orders-api"], ["idempotencyKey"] = "k" };

    private AuditHost _host = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // The order of the tokens: viewer, reviewer, operator, api-only, stranger, admin.
    public async ValueTask InitializeAsync() => _host = await AuditHost.CreateAsync(
        postgres,
        Ct,
        ("Mcp:AllowWriteTools", "true"), ("Mcp:PortalUrl", "https://audit.example.com/"),
        ("Access:Tokens:2:McpTools:0", "start_audit"), ("Access:Tokens:2:McpTools:1", "cancel_audit"), ("Access:Tokens:2:ApprovalTools:0", "start_audit"));

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    [Theory]
    [InlineData("2025-03-26")]
    [InlineData("2025-06-18")]
    [InlineData("2025-11-25")]
    [InlineData(Newest)]
    public async Task Should_Start_One_Audit_After_The_Approval_When_The_Client_Speaks_Any_Revision(string revision)
    {
        await using (var client = await ConnectAsync(revision))
        {
            Assert.Equal(revision, client.NegotiatedProtocolVersion);
            Assert.Contains("portal", await FailAsync(client));
            Assert.Contains("portal", await FailAsync(client));
        }

        // The client is gone, the request stays.
        using var person = _host.Client("admin");
        var request = Assert.Single(await ListAsync(person));
        Assert.Equal(("operator", "run.start", "waiting", true), (Text(request, "requester"), Text(request, "command"), Text(request, "status"), request.GetProperty("canDecide").GetBoolean()));
        Assert.Equal("{\n  \"mode\": \"full\",\n  \"repositories\": [\n    \"orders-api\"\n  ]\n}", Text(request, "content"));
        Assert.Equal(HttpStatusCode.OK, await DecideAsync(person, request, approved: true));

        await using var again = await ConnectAsync(revision);
        var first = await again.CallToolAsync("start_audit", Start, cancellationToken: Ct);
        var second = await again.CallToolAsync("start_audit", Start, cancellationToken: Ct);

        Assert.True(first.IsError != true);
        Assert.True(JsonElement.DeepEquals(first.StructuredContent!.Value, second.StructuredContent!.Value));
        Assert.Equal(1, await CountRunsAsync());
        var used = Assert.Single(await ListAsync(person));
        Assert.Equal(("used", first.StructuredContent.Value.GetProperty("id").GetString()), (Text(used, "status"), Text(used, "reference")));
        Assert.Contains("already used", await FailAsync(again, new(Start) { ["mode"] = "incremental" }));
        Assert.Contains("portal", await FailAsync(again, new(Start) { ["idempotencyKey"] = "next" }));

        // A tool outside the list needs nobody.
        Dictionary<string, object?> cancel = new() { ["workspace"] = "shop", ["run"] = first.StructuredContent.Value.GetProperty("id").GetString(), ["idempotencyKey"] = "stop" };
        Assert.True((await again.CallToolAsync("cancel_audit", cancel, cancellationToken: Ct)).IsError != true);
    }

    [Fact]
    public async Task Should_Send_The_Person_To_The_Portal_When_The_Client_Can_Open_It()
    {
        List<ElicitRequestParams> asked = [];
        using var person = _host.Client("admin");
        await using var client = await ConnectAsync(Newest, new ElicitationCapability { Url = new UrlElicitationCapability() }, async (request, _) =>
        {
            asked.Add(request!);
            Assert.Equal(HttpStatusCode.OK, await DecideAsync(person, Assert.Single(await ListAsync(person)), approved: true));
            return new ElicitResult { Action = "accept" };
        });

        var result = await client.CallToolAsync("start_audit", Start, cancellationToken: Ct);

        Assert.True(result.IsError != true);
        var question = Assert.Single(asked);
        Assert.Equal(("url", "https://audit.example.com/w/shop/approvals", null), (question.Mode, question.Url, question.RequestedSchema));
        Assert.Equal(1, await CountRunsAsync());
    }

    [Fact]
    public async Task Should_Believe_The_Portal_And_Not_The_Client_When_The_Client_Says_Yes()
    {
        var asked = 0;
        await using var client = await ConnectAsync(Newest, new ElicitationCapability { Url = new UrlElicitationCapability() }, (_, _) =>
        {
            asked++;
            return ValueTask.FromResult(new ElicitResult { Action = "accept" });
        });

        Assert.Contains("portal", await FailAsync(client));

        Assert.Equal((1, 0), (asked, await CountRunsAsync()));
    }

    [Fact]
    public async Task Should_Ask_For_Nothing_In_A_Form_When_The_Client_Has_Only_Forms()
    {
        await using var client = await ConnectAsync(Newest, new ElicitationCapability { Form = new FormElicitationCapability() }, static (_, _) => throw new InvalidOperationException("A form was asked for."));

        Assert.Contains("portal", await FailAsync(client));
    }

    [Fact]
    public async Task Should_Not_Get_Around_The_Person_When_The_Token_Is_Used_In_Rest()
    {
        await using var client = await ConnectAsync(Newest);
        await FailAsync(client);
        using var person = _host.Client("admin");
        var request = Assert.Single(await ListAsync(person));
        using var program = _host.Client("operator");

        // The same command waits here too, a different way to an audit is closed, and the client cannot decide for itself.
        using var start = await AuditHost.PostAsync(program, AuditHost.Runs, new { mode = "full" }, "rest", Ct);
        Assert.Equal(HttpStatusCode.Conflict, start.StatusCode);
        using var schedule = await AuditHost.SendAsync(
            program, HttpMethod.Put, "/api/v1/workspaces/shop/schedules/mine", new { mode = "full", cron = "0 0 2 * * ?", timeZone = "Etc/UTC" }, "s", Ct);
        Assert.Equal(HttpStatusCode.Forbidden, schedule.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, await DecideAsync(program, request, approved: true));
        using var reviewer = _host.Client("reviewer");
        Assert.Equal(HttpStatusCode.Forbidden, await DecideAsync(reviewer, request, approved: true));
        Assert.False(Assert.Single(await ListAsync(reviewer), item => Text(item, "id") == Text(request, "id")).GetProperty("canDecide").GetBoolean());
        using var limited = _host.Client("api-only");
        using var hidden = await limited.GetAsync(Approvals, Ct);
        Assert.Equal(HttpStatusCode.Forbidden, hidden.StatusCode);

        Assert.Equal(HttpStatusCode.OK, await DecideAsync(person, request, approved: false, "Synthetic: too early."));
        Assert.Equal(HttpStatusCode.BadRequest, await DecideAsync(person, request, approved: true));
        Assert.Contains("The reason: Synthetic: too early.", await FailAsync(client));
        Assert.Equal("Synthetic: too early.", Text(Assert.Single(await ListAsync(person), static item => Text(item, "status") == "refused"), "reason"));
        Assert.Equal(0, await CountRunsAsync());
    }

    private Task<McpClient> ConnectAsync(string revision, ElicitationCapability? elicitation = null, Func<ElicitRequestParams?, CancellationToken, ValueTask<ElicitResult>>? answer = null) =>
        _host.ConnectAsync("operator", Ct, new McpClientOptions
        {
            ProtocolVersion = revision,
            Capabilities = new ClientCapabilities { Elicitation = elicitation },
            Handlers = new McpClientHandlers { ElicitationHandler = answer },
        });

    private static async Task<string> FailAsync(McpClient client, Dictionary<string, object?>? request = null)
    {
        var result = await client.CallToolAsync("start_audit", request ?? Start, cancellationToken: Ct);
        Assert.True(result.IsError);
        return Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;
    }

    private static async Task<List<JsonElement>> ListAsync(HttpClient client) =>
        [.. (await client.GetFromJsonAsync<JsonElement>(Approvals, Ct)).GetProperty("items").EnumerateArray()];

    private static async Task<HttpStatusCode> DecideAsync(HttpClient client, JsonElement request, bool approved, string? reason = null)
    {
        using var response = await AuditHost.PostAsync(client, $"{Approvals}/{Text(request, "id")}/decision", new { approved, reason }, Guid.NewGuid().ToString(), Ct);
        return response.StatusCode;
    }

    private static string? Text(JsonElement item, string name) => item.GetProperty(name).GetString();

    private async Task<int> CountRunsAsync()
    {
        await using var scope = _host.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AuditMeshDbContext>().Runs.CountAsync(Ct);
    }
}
