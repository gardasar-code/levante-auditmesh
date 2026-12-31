using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Levante.AuditMesh.Domain.Runs;
using Levante.AuditMesh.Persistence.Postgres;
using Levante.AuditMesh.Tests.Integration.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Levante.AuditMesh.Tests.Integration.Api;

/// <summary>Three locks: the setting of the server, the list of the token and the role.</summary>
public sealed class McpWriteTests(PostgresFixture postgres) : IAsyncLifetime
{
    private static readonly string[] All = ["cancel_audit", "request_reverification", "start_audit", "triage_finding"];
    private AuditHost _host = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // The order of the tokens: viewer, reviewer, operator, api-only, stranger.
    public async ValueTask InitializeAsync() => _host = await AuditHost.CreateAsync(
        postgres,
        Ct,
        [
            ("Mcp:AllowWriteTools", "true"), .. Grant(0, All), .. Grant(1, "triage_finding"), .. Grant(2, All), .. Grant(3, "start_audit", "request_reverification"),
        ]);

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    [Fact]
    public async Task Should_Start_One_Audit_When_The_Call_Is_Repeated()
    {
        await using var client = await _host.ConnectAsync("operator", Ct);
        var tool = (await client.ListToolsAsync(cancellationToken: Ct)).Single(static item => item.Name == "start_audit").ProtocolTool;
        Assert.True(tool.Annotations is { ReadOnlyHint: false, IdempotentHint: true, OpenWorldHint: true });
        Assert.Contains("idempotencyKey", tool.InputSchema.GetProperty("required").EnumerateArray().Select(static item => item.GetString()));
        Dictionary<string, object?> request = new() { ["workspace"] = "shop", ["mode"] = "full", ["repositories"] = (string[])["orders-api"], ["idempotencyKey"] = "once" };

        var first = await SucceedAsync(client, "start_audit", request);
        var again = await SucceedAsync(client, "start_audit", request);

        Assert.True(JsonElement.DeepEquals(first, again));
        var id = first.GetProperty("id").GetGuid();
        var run = Assert.Single(await QueryAsync(static database => database.Runs));
        Assert.Equal((id, "operator", RunMode.Full), (run.Id, run.RequestedBy, run.Mode));
        Assert.Contains("already used", await FailAsync(client, "start_audit", new(request) { ["mode"] = "incremental" }));
        Assert.Contains("idempotency key", await FailAsync(client, "start_audit", new(request) { ["idempotencyKey"] = " " }));
        Assert.Contains("budget", await FailAsync(client, "start_audit", new(request) { ["idempotencyKey"] = "k", ["maxTokens"] = int.MaxValue }));

        Assert.Equal("cancelled", (await SucceedAsync(client, "cancel_audit", new() { ["workspace"] = "shop", ["run"] = id.ToString(), ["idempotencyKey"] = "stop" })).GetProperty("status").GetString());
        Assert.Equal(["operator mcp run.start accepted", "operator mcp run.cancel accepted"], await TrailAsync());
    }

    [Fact]
    public async Task Should_Record_A_Decision_And_Check_Again_When_A_Finding_Is_Named()
    {
        await _host.RunAsync(Ct, "orders-api");
        await using var reviewer = await _host.ConnectAsync("reviewer", Ct);
        await using var client = await _host.ConnectAsync("api-only", Ct);
        var finding = (await SucceedAsync(reviewer, "list_findings", new() { ["workspace"] = "shop" })).GetProperty("items")[0];
        Dictionary<string, object?> decision = new()
        {
            ["workspace"] = "shop",
            ["finding"] = finding.GetProperty("id").GetString(),
            ["status"] = "falsePositive",
            ["reason"] = "A lock protects it",
            ["expectedVersion"] = finding.GetProperty("version").GetInt64(),
            ["idempotencyKey"] = "d1",
        };
        Dictionary<string, object?> recheck = new() { ["workspace"] = "shop", ["finding"] = finding.GetProperty("id").GetString(), ["idempotencyKey"] = "r1" };

        Assert.Equal("falsePositive", (await SucceedAsync(reviewer, "triage_finding", decision)).GetProperty("status").GetString());
        Assert.Contains("expected", await FailAsync(reviewer, "triage_finding", new(decision) { ["idempotencyKey"] = "d2" }));
        Assert.Contains("A person can", await FailAsync(reviewer, "triage_finding", new(decision) { ["idempotencyKey"] = "d3", ["status"] = "resolved" }));
        Assert.Contains("Reopen", await FailAsync(client, "request_reverification", recheck));
        await SucceedAsync(reviewer, "triage_finding", new(decision) { ["idempotencyKey"] = "d4", ["status"] = "open", ["expectedVersion"] = finding.GetProperty("version").GetInt64() + 1 });

        var run = (await SucceedAsync(client, "request_reverification", recheck)).GetProperty("id").GetString();
        await _host.WorkAsync(Ct);

        var history = (await SucceedAsync(reviewer, "get_finding", new() { ["workspace"] = "shop", ["finding"] = finding.GetProperty("id").GetString() }));
        Assert.True(history.GetProperty("finding").GetProperty("lastVerifiedAt").GetDateTimeOffset() > finding.GetProperty("lastVerifiedAt").GetDateTimeOffset());
        Assert.Equal("orders-api", (await SucceedAsync(client, "get_run", new() { ["workspace"] = "shop", ["run"] = run })).GetProperty("run").GetProperty("repositories")[0].GetString());

        // The same through REST.
        using var rest = _host.Client("api-only");
        using var response = await AuditHost.PostAsync(rest, $"{AuditHost.Findings}/{finding.GetProperty("id").GetString()}/recheck", null, "r1", Ct);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Equal(run, (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetString());
    }

    [Theory]
    [InlineData("viewer", "", "ManageRuns")]
    [InlineData("reviewer", "triage_finding", "ManageRuns")]
    [InlineData("api-only", "request_reverification,start_audit", "not found")]
    [InlineData("stranger", "", "not found")]
    public async Task Should_Change_Nothing_When_The_Caller_May_Not_Start(string name, string shown, string message)
    {
        await using var client = await _host.ConnectAsync(name, Ct);

        // The list of the viewer has all tools, the role takes them away.
        var tools = (await client.ListToolsAsync(cancellationToken: Ct)).Select(static item => item.Name).Intersect(All).Order();
        Assert.Equal(shown, string.Join(',', tools));
        Assert.Contains(message, await FailAsync(client, "start_audit", new()
        {
            ["workspace"] = "shop",
            ["mode"] = "full",
            ["repositories"] = (string[])["orders-web"],
            ["idempotencyKey"] = "k",
        }));

        Assert.Empty(await QueryAsync(static database => database.Runs));
        Assert.Equal([$"{name} mcp run.start denied"], await TrailAsync());
    }

    [Fact]
    public async Task Should_Refuse_The_Tool_When_It_Is_Not_In_The_List_Of_The_Token()
    {
        await using var limited = await AuditHost.CreateAsync(postgres, Ct, [("Mcp:AllowWriteTools", "true"), .. Grant(2, "cancel_audit")]);
        await using var closed = await AuditHost.CreateAsync(postgres, Ct, [.. Grant(2, All)]);
        Dictionary<string, object?> request = new() { ["workspace"] = "shop", ["mode"] = "full", ["idempotencyKey"] = "k" };

        await using var client = await limited.ConnectAsync("operator", Ct);
        Assert.Contains("not granted", await FailAsync(client, "start_audit", request));

        // Without the setting of the server the tools do not exist, whatever the token says.
        await using var other = await closed.ConnectAsync("operator", Ct);
        Assert.Empty((await other.ListToolsAsync(cancellationToken: Ct)).Select(static item => item.Name).Intersect(All));
        await Assert.ThrowsAnyAsync<ModelContextProtocol.McpException>(async () => await other.CallToolAsync("start_audit", request, cancellationToken: Ct));

        // The same person still starts an audit in the portal.
        using var rest = limited.Client("operator");
        using var started = await AuditHost.PostAsync(rest, AuditHost.Runs, new { mode = "full" }, "k", Ct);
        Assert.Equal(HttpStatusCode.Accepted, started.StatusCode);
    }

    [Fact]
    public async Task Should_Stop_At_Once_When_A_Grant_Is_Taken_Back()
    {
        await using var client = await _host.ConnectAsync("operator", Ct);
        Dictionary<string, object?> request = new() { ["workspace"] = "shop", ["mode"] = "full", ["idempotencyKey"] = "k" };

        _host.Configure("Access:Tokens:2:McpTools:2", "triage_finding");
        Assert.Contains("not granted", await FailAsync(client, "start_audit", request));

        _host.Configure("Access:Tokens:2:ExpiresAt", "2020-01-01T00:00:00Z");
        await Assert.ThrowsAnyAsync<Exception>(async () => await client.CallToolAsync("list_workspaces", cancellationToken: Ct));
        using var rest = _host.Client("operator");
        using var refused = await rest.GetAsync("/api/v1/me", Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);

        // Damaged settings close the door for everybody and do not break the process.
        _host.Configure("Access:Tokens:0:Role", "7");
        using var viewer = _host.Client("viewer");
        using var closed = await viewer.GetAsync("/api/v1/me", Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, closed.StatusCode);
        _host.Configure("Access:Tokens:0:Role", "Viewer");
        using var open = await viewer.GetAsync("/api/v1/me", Ct);
        Assert.Equal(HttpStatusCode.OK, open.StatusCode);
    }

    private static IEnumerable<(string Key, string Value)> Grant(int token, params string[] tools) =>
        tools.Index().Select(item => ($"Access:Tokens:{token}:McpTools:{item.Index}", item.Item));

    private static async Task<JsonElement> SucceedAsync(McpClient client, string tool, Dictionary<string, object?> arguments)
    {
        var result = await client.CallToolAsync(tool, arguments, cancellationToken: Ct);
        Assert.True(result.IsError != true, string.Concat(result.Content.OfType<TextContentBlock>().Select(static item => item.Text)));
        return result.StructuredContent!.Value;
    }

    private static async Task<string> FailAsync(McpClient client, string tool, Dictionary<string, object?> arguments)
    {
        var result = await client.CallToolAsync(tool, arguments, cancellationToken: Ct);
        Assert.True(result.IsError);
        return Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;
    }

    private Task<List<string>> TrailAsync() => QueryAsync(static database => database.Database.SqlQuery<string>(
        $"SELECT actor || ' ' || lower(channel) || ' ' || command || ' ' || lower(outcome) AS \"Value\" FROM auditmesh.audit_log ORDER BY id"));

    private async Task<List<T>> QueryAsync<T>(Func<AuditMeshDbContext, IQueryable<T>> query)
    {
        await using var scope = _host.Services.CreateAsyncScope();
        return await query(scope.ServiceProvider.GetRequiredService<AuditMeshDbContext>()).ToListAsync(Ct);
    }
}
