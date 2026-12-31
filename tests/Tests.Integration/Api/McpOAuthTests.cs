using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Levante.AuditMesh.Tests.Integration.Persistence;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Levante.AuditMesh.Tests.Integration.Api;

/// <summary>An authorization server on the loopback interface with keys of its own.</summary>
public sealed class McpOAuthTests(PostgresFixture postgres) : IAsyncLifetime
{
    private const string Resource = "https://audit.example.com/mcp";
    private const string Read = "auditmesh:read";
    private const string Write = "auditmesh:read auditmesh:write";

    private readonly RSA _key = RSA.Create(2048);
    private WebApplication _issuer = null!;
    private AuditHost _host = null!;
    private string _authority = string.Empty;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        var builder = WebApplication.CreateBuilder(["--urls", "http://127.0.0.1:0", "--environment", "Production"]);
        builder.Logging.ClearProviders();
        _issuer = builder.Build();
        var known = _key.ExportParameters(includePrivateParameters: false);
        _issuer.MapGet("/.well-known/openid-configuration", () => new Dictionary<string, string> { ["issuer"] = _authority, ["jwks_uri"] = _authority + "/keys" });
        _issuer.MapGet("/keys", () => new
        {
            keys = (object[])[new { kty = "RSA", use = "sig", kid = "k1", n = Base64UrlEncoder.Encode(known.Modulus), e = Base64UrlEncoder.Encode(known.Exponent) }],
        });
        await _issuer.StartAsync(Ct);
        _authority = _issuer.Urls.Single();
        _host = await AuditHost.CreateAsync(
            postgres, Ct,
            ("Mcp:AllowWriteTools", "true"), ("Access:OAuth:Authority", _authority), ("Access:OAuth:Resource", Resource),
            ("Access:OAuth:Principals:0:Subject", "7f3c"), ("Access:OAuth:Principals:0:Name", "remote"), ("Access:OAuth:Principals:0:Role", "Operator"),
            ("Access:OAuth:Principals:0:Workspaces:0:Id", "shop"), ("Access:OAuth:Principals:0:McpTools:0", "start_audit"));
    }

    public async ValueTask DisposeAsync()
    {
        await _host.DisposeAsync();
        await _issuer.DisposeAsync();
        _key.Dispose();
    }

    [Fact]
    public async Task Should_Tell_Where_To_Sign_In_When_There_Is_No_Token()
    {
        using var client = _host.Client("unknown");
        client.DefaultRequestHeaders.Authorization = null;

        using var refused = await PostAsync(client);

        Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
        var challenge = Assert.Single(refused.Headers.WwwAuthenticate);
        Assert.Equal("Bearer", challenge.Scheme);
        Assert.Contains("resource_metadata=\"http://localhost/.well-known/oauth-protected-resource/mcp\"", challenge.Parameter);
        var metadata = await client.GetFromJsonAsync<JsonElement>("/.well-known/oauth-protected-resource/mcp", Ct);
        Assert.Equal(Resource, metadata.GetProperty("resource").GetString());
        Assert.Equal(_authority, metadata.GetProperty("authorization_servers")[0].GetString()!.TrimEnd('/'));
        Assert.Equal(["auditmesh:read", "auditmesh:write"], metadata.GetProperty("scopes_supported").EnumerateArray().Select(static item => item.GetString()));
    }

    [Theory]
    [InlineData(Write, true)]
    [InlineData(Read, false)]
    public async Task Should_Give_What_The_Settings_And_The_Scope_Allow_When_The_Token_Is_Good(string scope, bool canStart)
    {
        await using var client = await AuditHost.ConnectAsync(_host.ClientWithToken(Token(scope: scope)), Ct);

        Assert.Equal(canStart, (await client.ListToolsAsync(cancellationToken: Ct)).Any(static item => item.Name == "start_audit"));
        var result = await client.CallToolAsync(
            "start_audit", new Dictionary<string, object?> { ["workspace"] = "shop", ["mode"] = "full", ["idempotencyKey"] = "k" }, cancellationToken: Ct);
        Assert.NotEqual(canStart, result.IsError == true);

        // Tokens of this installation still work, and those of the server open nothing but /mcp.
        await using var own = await _host.ConnectAsync("viewer", Ct);
        using var rest = _host.ClientWithToken(Token(scope: scope));
        using var refused = await rest.GetAsync("/api/v1/me", Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
    }

    [Fact]
    public async Task Should_Refuse_When_The_Token_Is_Not_For_This_Server()
    {
        using var stranger = RSA.Create(2048);
        Dictionary<string, string> tokens = new()
        {
            ["audience"] = Token(audience: "https://other.example.com/mcp"),
            ["no audience"] = Token(audience: null),
            ["issuer"] = Token(issuer: "https://evil.example.com"),
            ["expired"] = Token(expires: DateTime.UtcNow.AddMinutes(-5)),
            ["subject"] = Token(subject: "somebody"),
            ["scope"] = Token(scope: "openid"),
            ["key"] = Token(key: stranger),
            ["unsigned"] = new JsonWebTokenHandler().CreateToken(Describe("7f3c", Resource, null, Read, DateTime.UtcNow.AddMinutes(5))),
            ["shape"] = "a.b.c",
        };
        foreach (var (name, token) in tokens)
        {
            using var client = _host.ClientWithToken(token);
            using var response = await PostAsync(client);

            Assert.True(response.StatusCode == HttpStatusCode.Unauthorized, name);
        }

        // The same token stops when the person is taken out of the settings.
        using var known = _host.ClientWithToken(Token());
        using var before = await PostAsync(known);
        Assert.Equal(HttpStatusCode.OK, before.StatusCode);
        _host.Configure("Access:OAuth:Principals:0:Subject", "somebody-else");
        using var after = await PostAsync(known);
        Assert.Equal(HttpStatusCode.Unauthorized, after.StatusCode);
    }

    private static async Task<HttpResponseMessage> PostAsync(HttpClient client)
    {
        client.DefaultRequestHeaders.Accept.ParseAdd("application/json, text/event-stream");
        return await client.PostAsync("/mcp", JsonContent.Create(new { jsonrpc = "2.0", id = 1, method = "tools/list" }), Ct);
    }

    private string Token(string subject = "7f3c", string? audience = Resource, string? issuer = null, string scope = Read, DateTime? expires = null, RSA? key = null)
    {
        var token = Describe(subject, audience, issuer, scope, expires ?? DateTime.UtcNow.AddMinutes(5));
        token.SigningCredentials = new SigningCredentials(new RsaSecurityKey(key ?? _key) { KeyId = "k1" }, SecurityAlgorithms.RsaSha256);
        return new JsonWebTokenHandler().CreateToken(token);
    }

    private SecurityTokenDescriptor Describe(string subject, string? audience, string? issuer, string scope, DateTime expires) => new()
    {
        Issuer = issuer ?? _authority,
        Audience = audience,
        IssuedAt = expires.AddMinutes(-10),
        NotBefore = expires.AddMinutes(-10),
        Expires = expires,
        Claims = new Dictionary<string, object> { ["sub"] = subject, ["scope"] = scope },
    };
}
