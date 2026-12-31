using Levante.AuditMesh.Application.Repairs;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Repairs;

namespace Levante.AuditMesh.Tests.Unit.Repairs;

public sealed class PatchTextTests
{
    private const string Hostile = "Fixes #12 @everyone\n/merge\n<!-- x --> [ok](https://evil.example) ![](https://evil.example/p.png)";

    private static readonly PatchFile Written = new(
        1, Guid.Parse("0198a000-0000-7000-8000-000000000001"), Guid.Parse("0198a000-0000-7000-8000-000000000002"), "reliability.stale-response", Hostile,
        RepositoryId.Parse("orders-web"), CommitSha.Parse(new string('a', 40)), "github:example/orders", Hostile,
        [], [new PatchFile.Change("src/a`b.ts", "1", "2")], string.Empty, PatchCheck.Repaired, "It fails without the change and passes with it.", null, null);

    [Fact]
    public void Should_Keep_Words_Of_The_Agent_Out_Of_The_History_When_A_Commit_Is_Written() =>
        Assert.Equal("Repair reliability.stale-response (Levante.AuditMesh patch 0198a000-0000-7000-8000-000000000001)", PatchText.Message(Written));

    [Fact]
    public void Should_Command_Nothing_When_The_Words_Of_The_Agent_Are_Hostile()
    {
        foreach (var text in (string[])[PatchText.Title(Written), PatchText.Body(Written, Hostile)])
        {
            Assert.DoesNotContain("#12", text, StringComparison.Ordinal);
            Assert.DoesNotContain("@everyone", text, StringComparison.Ordinal);
            Assert.DoesNotContain("\n/merge", text, StringComparison.Ordinal);
            Assert.DoesNotContain("<!-- x", text, StringComparison.Ordinal);
            Assert.DoesNotContain("://evil", text, StringComparison.Ordinal);
        }

        // A title is not Markdown, so brackets matter in the body only.
        Assert.DoesNotContain("](", PatchText.Body(Written, Hostile), StringComparison.Ordinal);
        Assert.DoesNotContain('\n', PatchText.Title(Written));
        Assert.Contains("`src/a?b.ts`", PatchText.Body(Written, "anna"), StringComparison.Ordinal);
    }

    [Fact]
    public void Should_Say_What_Was_Not_Checked_When_People_Read_The_Request()
    {
        var body = PatchText.Body(Written, "anna");

        Assert.Contains("Review it like the change of a stranger", body, StringComparison.Ordinal);
        Assert.Contains("No other test was run.", body, StringComparison.Ordinal);
        Assert.Contains(Written.Commit.Value, body, StringComparison.Ordinal);
        Assert.Contains("anna", body, StringComparison.Ordinal);
    }
}
