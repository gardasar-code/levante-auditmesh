using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Persistence.Postgres;
using Levante.AuditMesh.Tests.Integration.Api;
using Levante.AuditMesh.Tests.Integration.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Levante.AuditMesh.Tests.Integration.Operations;

/// <summary>
/// Asks everything the Host offers for real objects of somebody else. The lists come from the Host itself, so an endpoint or a tool that
/// is added later is checked too.
/// </summary>
public sealed class AccessMatrixTests(PostgresFixture postgres) : IAsyncLifetime
{
    private const string Workspace = "/api/v1/workspaces/{workspace}";
    private static readonly string[] Tools = ["cancel_audit", "request_reverification", "start_audit", "triage_finding"];

    private AuditHost _host = null!;
    private Dictionary<string, string> _ids = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _host = await AuditHost.CreateAsync(
            postgres, Ct, [("Mcp:AllowWriteTools", "true"), .. Enumerable.Range(0, 6).SelectMany(static token => Tools.Select((tool, index) => ($"Access:Tokens:{token}:McpTools:{index}", tool)))]);
        var run = await _host.RunAsync(Ct);
        await using var scope = _host.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<AuditMeshDbContext>();
        var id = Guid.Parse(run);
        await _host.ApplyAsync(
            static settings => settings with { PublishTargets = [new PublishTargetSettings { Id = "tracker", Kind = PublishKind.Fake, Repositories = [.. settings.Repositories.Select(static item => item.Id)] }] }, Ct);
        using var reviewer = _host.Client("reviewer");
        using var prepared = await AuditHost.PostAsync(reviewer, "/api/v1/workspaces/shop/publications", new { target = "tracker" }, "plan", Ct);
        var publication = (await prepared.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        _ids = new()
        {
            ["workspace"] = "shop",
            ["run"] = run,
            ["task"] = (await database.Tasks.FirstAsync(row => row.RunId == id, Ct)).Id.ToString(),
            // Both concern a repository that the smaller grant does not have.
            ["finding"] = (await database.Findings.FirstAsync(static row => row.Rule == "contract.response-nullability", Ct)).Id.ToString(),
            ["statement"] = (await database.Candidates.FirstAsync(row => row.RunId == id, Ct)).Id.ToString(),
            ["sha256"] = (await database.Reports.FirstAsync(row => row.RunId == id, Ct)).Sha256,
            ["schedule"] = "nightly",
            ["server"] = "schema-catalog",
            ["provider"] = "codex",
            ["repository"] = "orders-web",
            ["publication"] = publication.ToString(),
            ["baseRun"] = run,
            ["call"] = (await database.Executions.FirstAsync(row => row.RunId == id, Ct)).Id.ToString(),
            ["patch"] = Guid.NewGuid().ToString(),
            ["approval"] = Guid.NewGuid().ToString(),
            ["delivery"] = Guid.NewGuid().ToString(),
        };
    }

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    [Fact]
    public async Task Should_Need_A_Token_Everywhere_When_Nothing_Is_Public_By_Mistake()
    {
        var endpoints = Endpoints().ToList();
        Assert.True(endpoints.Count > 30);
        Assert.Equal(
            ["/api/v1/system", "/health/live", "/health/ready", "/hooks/{workspace}/{webhook}", "/openapi/{documentName}.json"],
            _host.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
                .Where(static item => item.Metadata.GetMetadata<IAllowAnonymous>() is not null)
                .Select(static item => "/" + item.RoutePattern.RawText!.TrimStart('/')).Order());

        foreach (var (method, path) in endpoints.Where(static item => item.Path != "/api/v1/system"))
        {
            Assert.Equal((path, HttpStatusCode.Unauthorized), (path, (await AskAsync("wrong", method, path)).Status));
        }
    }

    [Fact]
    public async Task Should_Look_Like_Nothing_When_The_Object_Belongs_To_Another_Workspace()
    {
        foreach (var (method, path) in Endpoints().Where(static item => item.Path.StartsWith(Workspace, StringComparison.Ordinal)))
        {
            var (status, text) = await AskAsync("synthetic-stranger", method, path);

            Assert.True(status == HttpStatusCode.NotFound, $"{method} {path}: {status} {text}");
            Assert.DoesNotContain("orders-", text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Should_Never_Name_The_Hidden_Repository_When_The_Grant_Is_Smaller()
    {
        foreach (var (method, path) in Endpoints())
        {
            var (status, text) = await AskAsync("synthetic-api-only", method, path);

            Assert.True((int)status < 500, $"{method} {path}: {status}");
            Assert.False(text.Contains("orders-web", StringComparison.Ordinal), $"{method} {path}: {text}");
            // The graph shows the visible sides of the links.
            if ((path.Contains("{id", StringComparison.Ordinal) && !path.EndsWith("/graph", StringComparison.Ordinal)) || path.Contains("{sha256}", StringComparison.Ordinal) || (path.EndsWith("{publication:guid}", StringComparison.Ordinal)))
            {
                Assert.True(status == HttpStatusCode.NotFound, $"{method} {path}: {status}");
            }
        }
    }

    [Fact]
    public async Task Should_Change_Nothing_When_The_Role_Only_Reads()
    {
        foreach (var (method, path) in Endpoints().Where(static item => item.Method != "GET"))
        {
            Assert.Equal((path, HttpStatusCode.Forbidden), (path, (await AskAsync("synthetic-viewer", method, path)).Status));
        }
    }

    [Theory]
    [InlineData("stranger", "orders-")]
    [InlineData("api-only", "orders-web")]
    public async Task Should_Answer_The_Same_Through_Mcp_When_The_Object_Is_Hidden(string name, string hidden)
    {
        await using var client = await _host.ConnectAsync(name, Ct);
        var tools = await client.ListToolsAsync(cancellationToken: Ct);
        Assert.True(tools.Count >= 19);
        // The clients are agents too. They must not let out what an agent has written.
        Assert.DoesNotContain(tools, static tool => tool.Name.Contains("patch", StringComparison.Ordinal) || tool.Name.Contains("repair", StringComparison.Ordinal));
        foreach (var tool in tools)
        {
            var properties = tool.JsonSchema.GetProperty("properties").EnumerateObject().Select(static item => item.Name).ToHashSet();
            var arguments = _ids.Where(item => properties.Contains(item.Key)).ToDictionary(static item => item.Key, static item => (object?)item.Value);
            foreach (var (key, value) in ((string, object)[])[
                ("idempotencyKey", tool.Name), ("mode", "full"), ("repositories", (string[])["orders-web"]), ("status", "falsePositive"), ("reason", "none"), ("expectedVersion", 1)])
            {
                if (properties.Contains(key) && Tools.Contains(tool.Name))
                {
                    arguments[key] = value;
                }
            }

            var result = await client.CallToolAsync(tool.Name, arguments, cancellationToken: Ct);

            var text = string.Concat(result.Content.OfType<TextContentBlock>().Select(static item => item.Text));
            Assert.False(text.Contains(hidden, StringComparison.Ordinal), $"{tool.Name}: {text}");
            if (properties.Contains(name == "stranger" ? "workspace" : "finding") || (properties.Contains("run") && tool.Name != "get_dependency_graph"))
            {
                Assert.True(result.IsError == true && text.Contains("not found", StringComparison.Ordinal), $"{tool.Name}: {text}");
            }
        }
    }

    private IEnumerable<(string Method, string Path)> Endpoints() => _host.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
        .Select(static item => (Path: "/" + item.RoutePattern.RawText!.Trim('/'), Methods: item.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? []))
        .Where(static item => item.Path.StartsWith("/api/", StringComparison.Ordinal))
        .SelectMany(static item => item.Methods.Select(method => (method, item.Path)));

    private async Task<(HttpStatusCode Status, string Text)> AskAsync(string token, string method, string pattern)
    {
        var path = pattern.Replace("{id:guid}", _ids[pattern.Contains("/findings/", StringComparison.Ordinal) ? "finding" : "run"], StringComparison.Ordinal)
            .Replace(":guid}", "}", StringComparison.Ordinal);
        path = _ids.Aggregate(path, static (text, item) => text.Replace($"{{{item.Key}}}", item.Value, StringComparison.Ordinal));
        Assert.DoesNotContain('{', path);
        // Everything an endpoint can ask for, so that the answer is about the access and not about a missing value.
        path += pattern.EndsWith("/preview", StringComparison.Ordinal) ? "?cron=0%200%202%20*%20*%20%3F&timeZone=Etc%2FUTC" : method == "DELETE" ? "?expectedVersion=1"
            : method == "POST" && pattern.EndsWith("/alerts", StringComparison.Ordinal) ? $"?source=ci&repository=orders-web&commit={new string('a', 40)}" : string.Empty;
        object? body = method is "GET" or "DELETE" ? null : pattern[(pattern.LastIndexOf('/') + 1)..] switch
        {
            "runs" => new { mode = "full", repositories = (string[])["orders-web"] },
            "triage" => new { status = "falsePositive", reason = "none", expectedVersion = 1 },
            "{schedule}" => new { mode = "full", cron = "0 0 2 * * ?", timeZone = "Etc/UTC", repositories = (string[])["orders-web"] },
            "suspend" => new { suspended = true, expectedVersion = 0 },
            "update" => new { },
            "publications" => new { target = "tracker" },
            "refuse" or "withdraw" => new { reason = "none" },
            "approve" => new { contentHash = "none" },
            "patches" => new { commit = new string('a', 40) },
            "decision" => new { approved = true },
            "pause" => new { paused = true, expectedVersion = 1 },
            _ => null,
        };
        using var client = _host.ClientWithToken(token);
        using var response = await AuditHost.SendAsync(client, new HttpMethod(method), path, body, Guid.NewGuid().ToString(), Ct);
        return (response.StatusCode, Encoding.UTF8.GetString(await response.Content.ReadAsByteArrayAsync(Ct)));
    }
}
