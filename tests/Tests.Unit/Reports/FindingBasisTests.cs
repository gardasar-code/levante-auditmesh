using Levante.AuditMesh.Application.Queries;
using Levante.AuditMesh.Application.Reproduction;

namespace Levante.AuditMesh.Tests.Unit.Reports;

public sealed class FindingBasisTests
{
    [Theory]
    [InlineData(null, FindingBasis.Source)]
    [InlineData(TestOutcome.Inconclusive, FindingBasis.Source)]
    [InlineData(TestOutcome.NotReproduced, FindingBasis.Source)]
    [InlineData(TestOutcome.Reproduced, FindingBasis.Test)]
    public void Should_Name_A_Test_Only_When_It_Reproduced_The_Defect(TestOutcome? outcome, FindingBasis expected)
    {
        var details = Sample.Details();
        details = details with
        {
            Statement = details.Statement with { Assumptions = ["The list can be empty."] },
            Verification = details.Verification with { Test = outcome is { } known ? new TestDetails(known, "r") : null },
        };

        var view = FindingView.From(Sample.Finding(), details);

        Assert.Equal((expected, 1), (view.Basis, view.Assumptions));
        Assert.Null(FindingView.From(Sample.Finding()).Basis);
    }
}
