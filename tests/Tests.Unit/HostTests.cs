using System.Net;
using System.Net.Http.Json;
using Levante.AuditMesh.Application;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Levante.AuditMesh.Tests.Unit;

public sealed class HostTests : IDisposable
{
    private readonly WebApplicationFactory<Program> _host =
        new WebApplicationFactory<Program>().WithWebHostBuilder(static web => web.UseEnvironment("Production"));

    [Fact]
    public async Task Should_Report_Liveness_When_The_Process_Runs()
    {
        using var client = _host.CreateClient();

        var response = await client.GetAsync("/health/live", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Should_Not_Be_Ready_When_The_Database_Is_Not_Configured()
    {
        using var client = _host.CreateClient();

        var response = await client.GetAsync("/health/ready", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("Unhealthy", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Should_Refuse_When_The_Request_Names_Another_Host()
    {
        using var client = _host.CreateClient();
        client.DefaultRequestHeaders.Host = "attacker.example";

        var response = await client.GetAsync("/api/v1/system", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Should_Return_The_Version_When_The_System_Is_Asked()
    {
        using var client = _host.CreateClient();

        var info = await client.GetFromJsonAsync<ProductInfo>("/api/v1/system", TestContext.Current.CancellationToken);

        Assert.Equal(ProductInfo.Current, info);
        Assert.NotEqual("unknown", info?.Version);
    }

    [Fact]
    public async Task Should_Return_Problem_Details_When_The_Caller_Is_Unknown()
    {
        using var client = _host.CreateClient();

        var response = await client.GetAsync("/api/v1/me", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Should_Not_Start_When_The_Settings_File_Is_Not_Valid()
    {
        var file = Path.GetTempFileName();
        await File.WriteAllTextAsync(file, "schemaVersion: 1\nworkspaces: []\n", TestContext.Current.CancellationToken);
        await using var host = _host.WithWebHostBuilder(web => web.UseSetting("Settings:File", file));

        var exception = Assert.Throws<InvalidOperationException>(host.CreateClient);

        Assert.Contains("line 2, workspaces: At least one workspace is required.", exception.Message, StringComparison.Ordinal);
        File.Delete(file);
    }

    public void Dispose() => _host.Dispose();
}
