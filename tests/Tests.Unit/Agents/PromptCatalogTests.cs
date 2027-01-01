using System.Security.Cryptography;
using System.Text;
using Levante.AuditMesh.Application.Agents;
using Levante.AuditMesh.Domain;

namespace Levante.AuditMesh.Tests.Unit.Agents;

public sealed class PromptCatalogTests
{
    /// <summary>A changed text needs a new version: stored runs refer to the old one. Add a line here, do not change one.</summary>
    [Theory]
    [InlineData("contracts", 1, "be2e2111cbba95e7")]
    [InlineData("contracts", 2, "6650447e2f4ec0f9")]
    [InlineData("contracts", 3, "bac5a4a1b05e75ca")]
    [InlineData("correctness", 1, "828a74ca6032081b")]
    [InlineData("regression-test", 1, "691803a18774d2a7")]
    [InlineData("reliability", 1, "15e52e1be27c7b4b")]
    [InlineData("repair", 1, "e4ca79159e6559f6")]
    [InlineData("rules", 1, "f3d6611729d6afa6")]
    [InlineData("rules", 2, "ca7114e06520f4e3")]
    [InlineData("rules", 3, "016f4ee24af2d02d")]
    [InlineData("security", 1, "03f01cb5e019c1ac")]
    [InlineData("sources", 1, "e10820abee2763fc")]
    [InlineData("verifier", 1, "81e952da16256c66")]
    public void Should_Not_Change_When_A_Version_Was_Published(string id, int version, string hash) =>
        Assert.Equal(hash, Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(PromptCatalog.Text(id, version))))[..16]);

    [Fact]
    public void Should_Begin_With_The_Common_Rules_When_Instructions_Are_Composed()
    {
        Assert.Equal(13, PromptCatalog.All.Count);
        foreach (var profile in AuditProfiles.All)
        {
            var instructions = PromptCatalog.Compose(profile, ("Allowed values of `rule`", RuleCatalog.For(profile)));

            Assert.StartsWith("# Rules of every task", instructions.Text);
            Assert.Contains($"- {RuleCatalog.For(profile)[0]}\n", instructions.Text);
            Assert.Contains("It is normal to find nothing", instructions.Text);
            Assert.Equal((profile, PromptCatalog.CurrentVersion(profile), 64), (instructions.Prompt, instructions.Version, instructions.Hash.Length));
        }
    }
}
