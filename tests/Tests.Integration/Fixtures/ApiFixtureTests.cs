using static Levante.AuditMesh.Tests.Integration.Fixtures.FixtureProgram;

namespace Levante.AuditMesh.Tests.Integration.Fixtures;

/// <summary>The labels are true: every defect really happens and every counterexample really works.</summary>
public sealed class ApiFixtureTests
{
    [Theory]
    [InlineData("guest-orders", "sold twice")]
    [InlineData("stock-lock", "sold once")]
    [InlineData("stock-regression", "sold twice")]
    public async Task Should_Behave_As_Labelled_When_The_API_Runs(string commit, string stock)
    {
        var output = await RunApiAsync(commit);

        Assert.Contains("\"customerName\":null", output, StringComparison.Ordinal);
        Assert.Contains("stock=" + stock, output, StringComparison.Ordinal);
        Assert.Contains("reservation=sold once", output, StringComparison.Ordinal);
        Assert.Contains("export=finished", output, StringComparison.Ordinal);
    }
}
