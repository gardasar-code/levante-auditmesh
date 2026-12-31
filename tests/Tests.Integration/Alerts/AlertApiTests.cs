using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Levante.AuditMesh.Application.Alerts;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Tests.Integration.Api;
using Levante.AuditMesh.Tests.Integration.Persistence;

namespace Levante.AuditMesh.Tests.Integration.Alerts;

/// <summary>The way of a pipeline: one request with the file of the tool.</summary>
public sealed class AlertApiTests(PostgresFixture postgres) : IAsyncLifetime
{
    private const string Alerts = "/api/v1/workspaces/shop/alerts";

    private AuditHost _host = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _host = await AuditHost.CreateAsync(postgres, Ct);
        await _host.ApplyAsync(
            static settings => settings with
            {
                AlertSources = [new AlertSourceSettings { Id = "ci", Enabled = true, Repositories = [.. settings.Repositories.Select(static item => item.Id)], Tools = ["synthetic-lint"] }],
            }, Ct);
    }

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    [Fact]
    public async Task Should_Answer_The_Same_When_A_Pipeline_Repeats_Its_Upload()
    {
        var (status, first) = await SendAsync("operator", "orders-api", "build-1", Sarif("synthetic-lint"));
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal((1, "accepted"), (first.GetProperty("imports")[0].GetProperty("kept").GetInt32(), first.GetProperty("imports")[0].GetProperty("status").GetString()));

        var (_, again) = await SendAsync("operator", "orders-api", "build-1", Sarif("synthetic-lint"));
        Assert.Equal(first.GetRawText(), again.GetRawText());
        Assert.Equal(HttpStatusCode.Conflict, (await SendAsync("operator", "orders-api", "build-1", Sarif("other"))).Status);
        Assert.Single(await ListAsync("viewer"));
    }

    [Fact]
    public async Task Should_Let_The_Pipeline_Notice_When_A_File_Is_Refused()
    {
        var (status, answer) = await SendAsync("operator", "orders-api", "build-1", Sarif("other"));
        Assert.Equal((HttpStatusCode.UnprocessableEntity, "rejected"), (status, answer.GetProperty("imports")[0].GetProperty("status").GetString()));

        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await SendAsync("operator", "orders-api", "build-2", "nothing")).Status);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await SendAsync("operator", "orders-api", "build-3", new string(' ', AlertImports.MaxBytes + 1))).Status);
        Assert.Equal(["The file is not valid JSON.", "The settings do not approve this tool."], (await ListAsync("viewer")).Select(static item => item.GetProperty("reason").GetString()));
    }

    [Fact]
    public async Task Should_Show_And_Take_Only_What_The_Caller_May_See_When_The_Grant_Is_Smaller()
    {
        await SendAsync("operator", "orders-web", "build-1", Sarif("synthetic-lint"));
        await SendAsync("operator", "orders-api", "build-2", Sarif("synthetic-lint"));

        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync("api-only", "orders-web", "build-3", Sarif("synthetic-lint"))).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync("reviewer", "orders-api", "build-3", Sarif("synthetic-lint"))).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync("operator", "unknown", "build-3", Sarif("synthetic-lint"))).Status);
        Assert.Equal("orders-api", Assert.Single(await ListAsync("api-only")).GetProperty("repository").GetString());
        Assert.Equal(2, (await ListAsync("viewer")).Count);
    }

    private static string Sarif(string tool) => $$"""
        {
          "version": "2.1.0",
          "runs": [{
            "tool": { "driver": { "name": "{{tool}}" } },
            "results": [{ "ruleId": "L1", "message": { "text": "t" }, "locations": [{ "physicalLocation": { "artifactLocation": { "uri": "src/a.ts" }, "region": { "startLine": 1 } } }] }]
          }]
        }
        """;

    private async Task<(HttpStatusCode Status, JsonElement Body)> SendAsync(string name, string repository, string key, string content)
    {
        using var client = _host.Client(name);
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{Alerts}?source=ci&repository={repository}&commit={_host.Commit("orders-api", "baseline")}")
        {
            Content = new StringContent(content, Encoding.UTF8, new MediaTypeHeaderValue("application/sarif+json")),
        };
        request.Headers.Add("Idempotency-Key", key);
        using var response = await client.SendAsync(request, Ct);
        return (response.StatusCode, await response.Content.ReadFromJsonAsync<JsonElement>(Ct));
    }

    private async Task<List<JsonElement>> ListAsync(string name)
    {
        using var client = _host.Client(name);
        return [.. (await client.GetFromJsonAsync<JsonElement>(Alerts, Ct)).GetProperty("items").EnumerateArray()];
    }
}
