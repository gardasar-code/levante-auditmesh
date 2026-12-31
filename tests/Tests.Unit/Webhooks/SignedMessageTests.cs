using System.Text;
using Levante.AuditMesh.Application.Webhooks;

namespace Levante.AuditMesh.Tests.Unit.Webhooks;

public sealed class SignedMessageTests
{
    /// <summary>The example of the documentation of GitHub.</summary>
    private const string GitHubKey = "It's a Secret to Everybody";
    private const string GitHubSignature = "sha256=757107ea0eb2509fc211221cce984b8a37570b6d7586c22c46f4379c8b043e17";

    private const string Key = "whsec_c3ludGhldGljLXNpZ25pbmcta2V5";

    [Fact]
    public void Should_Accept_The_Example_Of_GitHub_When_Nothing_Was_Changed()
    {
        Assert.True(SignedMessage.IsSignedByGitHub(GitHubKey, GitHubSignature, "Hello, World!"u8));
        Assert.False(SignedMessage.IsSignedByGitHub(GitHubKey, GitHubSignature, "Hello, World"u8));
        Assert.False(SignedMessage.IsSignedByGitHub("another", GitHubSignature, "Hello, World!"u8));
        Assert.False(SignedMessage.IsSignedByGitHub(GitHubKey, string.Empty, "Hello, World!"u8));
        Assert.False(SignedMessage.IsSignedByGitHub(GitHubKey, GitHubSignature["sha256=".Length..], "Hello, World!"u8));
    }

    [Fact]
    public void Should_Cover_Id_Moment_And_Body_When_The_Format_Is_Standard_Webhooks()
    {
        var body = Encoding.UTF8.GetBytes("""{"a":"é"}""");
        var signature = SignedMessage.Sign(Key, "one", "1700000000", body);

        Assert.StartsWith("v1,", signature, StringComparison.Ordinal);
        Assert.True(SignedMessage.IsSigned(Key, "one", "1700000000", signature, body));
        // While a key is replaced there are two signatures.
        Assert.True(SignedMessage.IsSigned(Key, "one", "1700000000", $"v1,AAAA {signature}", body));
        Assert.False(SignedMessage.IsSigned(Key, "two", "1700000000", signature, body));
        Assert.False(SignedMessage.IsSigned(Key, "one", "1700000001", signature, body));
        Assert.False(SignedMessage.IsSigned(Key, "one", "1700000000", signature, "{}"u8));
        Assert.False(SignedMessage.IsSigned(Key, "one", "1700000000", signature["v1,".Length..], body));
    }

    [Fact]
    public void Should_Compute_The_Same_As_The_Example_When_The_Specification_Is_Followed() => Assert.Equal(
        "v1,g0hM9SsE+OTPJTGt/tmIKtSyZlE3uFJELVlNIOLJ1OE=",
        SignedMessage.Sign("whsec_MfKQ9r8GKYqrTwjUPD8ILPZIo2LaLaSw", "msg_p5jXN8AQM9LWM0D4loKWxJek", "1614265330", """{"test": 2432232314}"""u8));

    [Fact]
    public void Should_Refuse_To_Work_When_The_Key_Is_Damaged() =>
        Assert.Throws<InvalidOperationException>(static () => SignedMessage.Sign("whsec_%%%", "one", "1", "{}"u8));
}
