using Levante.AuditMesh.Host;

namespace Levante.AuditMesh.Tests.Unit;

public sealed class HostCommandTests
{
    [Theory]
    [InlineData("validate")]
    [InlineData("validate", "a.yaml", "b.yaml")]
    [InlineData("discover", "a.yaml", "shop")]
    [InlineData("migarte")]
    [InlineData("migrate", "now")]
    [InlineData("worker", "2")]
    [InlineData("")]
    public void Should_Explain_Instead_Of_Starting_When_The_Command_Is_Wrong(params string[] arguments) =>
        Assert.Contains("validate <file>", HostCommand.Problem(arguments), StringComparison.Ordinal);

    [Theory]
    [InlineData]
    [InlineData("worker")]
    [InlineData("migrate")]
    [InlineData("adopt-storage")]
    [InlineData("validate", "a.yaml")]
    [InlineData("discover", "a.yaml", "shop", "catalog")]
    [InlineData("mcp-bridge", "http://127.0.0.1:5000/mcp")]
    [InlineData("--urls", "http://127.0.0.1:5000")]
    [InlineData("--environment=Development")]
    public void Should_Accept_When_The_Command_Is_Known(params string[] arguments) => Assert.Null(HostCommand.Problem(arguments));
}
