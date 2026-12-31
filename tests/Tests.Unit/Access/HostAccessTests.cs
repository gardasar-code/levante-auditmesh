using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Options;

namespace Levante.AuditMesh.Tests.Unit.Access;

public sealed class HostAccessTests
{
    private const string Token = "synthetic-token";

    [Theory]
    [InlineData(null, "/api/v1/me")]
    [InlineData("wrong", "/api/v1/me")]
    [InlineData("expired", "/api/v1/me")]
    [InlineData(null, "/mcp")]
    [InlineData("wrong", "/mcp")]
    public async Task Should_Refuse_When_The_Token_Is_Missing_Or_Not_Valid(string? token, string path)
    {
        await using var host = Create();
        using var client = CreateClient(host, token);

        using var response = path == "/mcp"
            ? await client.PostAsJsonAsync(path, new { }, TestContext.Current.CancellationToken)
            : await client.GetAsync(path, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Should_Describe_The_Caller_When_The_Token_Is_Valid()
    {
        await using var host = Create();
        using var client = CreateClient(host, Token);

        var caller = await client.GetFromJsonAsync<JsonElement>("/api/v1/me", TestContext.Current.CancellationToken);

        Assert.Equal("""{"name":"local","role":"viewer","workspaces":["shop"]}""", caller.GetRawText());
    }

    [Theory]
    [InlineData("Access:Version", "2")]
    [InlineData("Access:Tokens:0:Sha256", Token)]
    [InlineData("Access:Tokens:0:Role", "0")]
    [InlineData("Access:Tokens:0:Workspaces:0:Id", "../shop")]
    [InlineData("Access:Tokens:1:Name", "local")]
    public void Should_Not_Start_When_The_Configuration_Is_Not_Valid(string key, string value)
    {
        using var host = Create((key, value));

        var exception = Assert.Throws<OptionsValidationException>(host.CreateClient);

        Assert.DoesNotContain(Token, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Should_Not_Start_When_The_Token_Is_Written_As_Plain_Text()
    {
        using var host = Create(("Access:Tokens:0:Token", Token));

        var exception = Assert.Throws<InvalidOperationException>(host.CreateClient);

        Assert.DoesNotContain(Token, exception.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("http://127.0.0.1:0", false, true)]
    [InlineData("http://0.0.0.0:0", false, false)]
    [InlineData("http://[::]:0", false, false)]
    [InlineData("http://0.0.0.0:0", true, true)]
    public void Should_Listen_Only_On_Loopback_When_It_Is_Not_Allowed_Otherwise(string url, bool allowed, bool starts)
    {
        using var host = Create(("urls", url), ("Access:AllowNonLoopback", allowed.ToString()));
        host.UseKestrel();

        var exception = Record.Exception(host.StartServer);

        Assert.Equal(starts, exception is null);
        Assert.True(starts || exception!.Message.Contains("loopback", StringComparison.Ordinal), exception?.Message);
    }

    private static WebApplicationFactory<Program> Create(params (string Key, string Value)[] settings) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(web =>
        {
            web.UseEnvironment("Production");
            AddToken(web, 0, "local", Token);
            AddToken(web, 1, "old", "expired");
            web.UseSetting("Access:Tokens:1:ExpiresAt", "2020-01-01T00:00:00Z");
            foreach (var (key, value) in settings)
            {
                web.UseSetting(key, value);
            }
        });

    private static void AddToken(IWebHostBuilder web, int index, string name, string token)
    {
        var section = $"Access:Tokens:{index}:";
        web.UseSetting(section + "Name", name);
        web.UseSetting(section + "Sha256", Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token))));
        web.UseSetting(section + "Role", "Viewer");
        web.UseSetting(section + "Workspaces:0:Id", "shop");
    }

    private static HttpClient CreateClient(WebApplicationFactory<Program> host, string? token)
    {
        var client = host.CreateClient();
        client.DefaultRequestHeaders.Authorization = token is null ? null : new AuthenticationHeaderValue("Bearer", token);
        return client;
    }
}
