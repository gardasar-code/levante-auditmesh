using System.Text.Json;
using Levante.AuditMesh.Application;
using Levante.AuditMesh.Application.Security;
using Levante.AuditMesh.Domain;

namespace Levante.AuditMesh.Tests.Unit.Security;

/// <summary>The credentials here are invented and are put together at run time, so that secret scanners do not report them.</summary>
public sealed class SecretTests
{
    private static readonly string Letters = string.Concat(Enumerable.Repeat("Ab3", 12));

    public static TheoryData<string, string> Credentials => new()
    {
        { "postgres://admin:hunter22@db.example/shop", "hunter22" },
        { "Authorization: Bearer abcdef.ghijk", "abcdef.ghijk" },
        { "key is " + "ghp_" + Letters, Letters },
        { "key is " + "glpat-" + Letters, Letters },
        { "key is " + "sk-" + Letters, Letters },
        { "key is " + "AKIA" + "ABCDEFGHIJKLMNOP", "ABCDEFGHIJKLMNOP" },
        { "eyJhbGciOiJub25l" + ".eyJzdWIiOiJ0ZXN0" + ".c2lnbmF0dXJl", "eyJzdWIiOiJ0ZXN0" },
        { "Password=correct horse; Host=db", "correct" },
        { "\"clientSecret\": \"not a real one\"", "not a real one" },
        { "API_KEY=zxcv1234asdf", "zxcv1234asdf" },
        { "-----BEGIN " + "PRIVATE KEY-----\nMIIBfake\n-----END " + "PRIVATE KEY-----", "MIIBfake" },
        { "-----BEGIN " + "RSA PRIVATE KEY-----\nMIIBcut", "MIIBcut" },
    };

    [Theory]
    [MemberData(nameof(Credentials))]
    public void Should_Remove_The_Value_When_The_Text_Has_A_Credential(string text, string secret)
    {
        var redacted = Redactor.Redact(text);

        Assert.DoesNotContain(secret, redacted, StringComparison.Ordinal);
        Assert.Contains(Redactor.Mark, redacted, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("public Task RunAsync(CancellationToken cancellationToken = default)")]
    [InlineData("var token = GetToken();")]
    [InlineData("see https://example.com/a?b=c@d")]
    [InlineData("if (order.Total > 100) return;")]
    public void Should_Keep_The_Text_When_It_Is_Ordinary_Code(string text) => Assert.Equal(text, Redactor.Redact(text));

    [Fact]
    public void Should_Keep_The_Name_When_The_Value_Is_A_Reference() =>
        Assert.Equal("secret:git-read", SecretRef.Parse("secret:git-read").ToString());

    [Theory]
    [InlineData("plain-value")]
    [InlineData("secret:Hunter 22")]
    [InlineData("secret:../etc")]
    [InlineData("SECRET:name")]
    public void Should_Refuse_Without_Repeating_When_The_Credential_Is_Not_A_Reference(string value)
    {
        var exception = Assert.Throws<FormatException>(() => SecretRef.Parse(value));

        Assert.DoesNotContain(value, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Should_Refuse_When_JSON_Has_An_Unknown_Member_Or_A_Wrong_Id()
    {
        Assert.Equal("\"shop\"", JsonSerializer.Serialize(WorkspaceId.Parse("shop"), AuditMeshJson.Options));
        Assert.Throws<JsonException>(static () => JsonSerializer.Deserialize<WorkspaceId>("\"../x\"", AuditMeshJson.Options));
        Assert.Throws<JsonException>(static () => JsonSerializer.Deserialize<WorkspaceId>("1", AuditMeshJson.Options));
        Assert.Throws<JsonException>(static () => JsonSerializer.Deserialize<ContractVersions>("{\"x\":1}", AuditMeshJson.Options));
    }
}
