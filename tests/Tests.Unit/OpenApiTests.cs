using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Levante.AuditMesh.Tests.Unit;

public sealed class OpenApiTests
{
    /// <summary>
    /// The clients are generated from the file in the repository, so a change of the contract has to be visible in a review. To accept it,
    /// run the test with <c>AUDITMESH_UPDATE_OPENAPI=1</c>.
    /// </summary>
    [Fact]
    public async Task Should_Match_The_Document_In_The_Repository_When_The_Api_Is_Described()
    {
        await using var host = new WebApplicationFactory<Program>().WithWebHostBuilder(static web => web.UseEnvironment("Production"));
        using var client = host.CreateClient();

        var document = JsonNode.Parse(await client.GetStringAsync("/openapi/v1.json", TestContext.Current.CancellationToken))!;

        var actual = document.ToJsonString(new JsonSerializerOptions { WriteIndented = true, NewLine = "\n" }) + "\n";
        var file = Path.Combine(RepositoryRoot(), "docs", "api", "openapi.v1.json");
        if (Environment.GetEnvironmentVariable("AUDITMESH_UPDATE_OPENAPI") == "1")
        {
            await File.WriteAllTextAsync(file, actual, TestContext.Current.CancellationToken);
        }

        Assert.Equal((await File.ReadAllTextAsync(file, TestContext.Current.CancellationToken)).ReplaceLineEndings("\n"), actual);
        Assert.All(document["paths"]!.AsObject(), static path => Assert.StartsWith("/api/v1/", path.Key));
    }

    private static string RepositoryRoot()
    {
        var directory = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(directory, "Levante.AuditMesh.slnx")))
        {
            directory = Path.GetDirectoryName(directory)!;
        }

        return directory;
    }
}
