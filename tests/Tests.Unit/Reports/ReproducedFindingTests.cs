using Levante.AuditMesh.Application.Queries;
using Levante.AuditMesh.Application.Reproduction;

namespace Levante.AuditMesh.Tests.Unit.Reports;

public sealed class ReproducedFindingTests
{
    [Theory]
    [InlineData(null, false)]
    [InlineData(TestOutcome.Inconclusive, false)]
    [InlineData(TestOutcome.NotReproduced, false)]
    [InlineData(TestOutcome.Reproduced, true)]
    public void Should_Be_Reproduced_Only_When_A_Test_Showed_The_Defect(TestOutcome? outcome, bool expected)
    {
        var details = Sample.Details();
        details = details with
        {
            Statement = details.Statement with { Assumptions = ["The list can be empty."] },
            Verification = details.Verification with { Test = outcome is { } known ? new TestDetails(known, "r") : null },
        };

        var view = FindingView.From(Sample.Finding(), details);

        Assert.Equal((expected, 1), (view.Reproduced, view.Assumptions));
        Assert.Null(FindingView.From(Sample.Finding()).Reproduced);
    }
}
