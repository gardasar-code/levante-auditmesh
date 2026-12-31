using Levante.AuditMesh.Application.Publishing;
using Levante.AuditMesh.Domain.Findings;
using Levante.AuditMesh.Tests.Unit.Reports;

namespace Levante.AuditMesh.Tests.Unit.Publishing;

public sealed class IssueTextTests
{
    [Fact]
    public void Should_Hold_No_Credential_Mention_Or_Command_When_The_Words_Try_It()
    {
        var issue = IssueText.Create(Sample.Finding(), Sample.Details(), ["audit"]);

        Assert.DoesNotContain("correct-horse", issue.Title + issue.Body, StringComparison.Ordinal);
        Assert.DoesNotContain('\u202E', issue.Title + issue.Body);
        Assert.DoesNotContain("@team", issue.Body, StringComparison.Ordinal);
        Assert.DoesNotContain("&#64;team", issue.Body, StringComparison.Ordinal);
        Assert.DoesNotContain("#12", issue.Body, StringComparison.Ordinal);
        Assert.DoesNotContain("https://", issue.Body, StringComparison.Ordinal);
        Assert.DoesNotContain(issue.Body.Split('\n'), static line => line.StartsWith('/'));
        Assert.Contains("- `orders-api: src/Orders Api/A#1 [x].cs:3-7` at `aaaaaaaaaaaa`", issue.Body, StringComparison.Ordinal);
        Assert.EndsWith(IssueText.Marker(Sample.Finding().Id) + "\n", issue.Body, StringComparison.Ordinal);
    }

    [Fact]
    public void Should_Change_The_Hash_When_The_Meaning_Changes_And_Not_For_A_Newer_Commit()
    {
        var first = IssueText.Create(Sample.Finding(), Sample.Details('a'), []);

        Assert.Equal(first.Hash, IssueText.Create(Sample.Finding(), Sample.Details('b'), []).Hash);
        Assert.NotEqual(first.Hash, IssueText.Create(Sample.Finding(), Sample.Details('a', "Another cause"), []).Hash);
        Assert.NotEqual(first.Hash, IssueText.Create(Sample.Finding(), Sample.Details('a'), ["audit"]).Hash);
        Assert.NotEqual(first.Hash, IssueText.Create(Sample.Finding(FindingStatus.Resolved), Sample.Details('a'), []).Hash);
    }

    [Theory]
    [InlineData(FindingStatus.Open, false)]
    [InlineData(FindingStatus.Regressed, false)]
    [InlineData(FindingStatus.Resolved, true)]
    [InlineData(FindingStatus.FalsePositive, true)]
    [InlineData(FindingStatus.AcceptedRisk, true)]
    [InlineData(FindingStatus.Suppressed, true)]
    public void Should_Be_Closed_When_The_Finding_Needs_No_Work(FindingStatus status, bool closed) =>
        Assert.Equal(closed, IssueText.Create(Sample.Finding(status), Sample.Details(), []).Closed);
}
