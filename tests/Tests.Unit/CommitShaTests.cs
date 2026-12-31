using Levante.AuditMesh.Domain;

namespace Levante.AuditMesh.Tests.Unit;

public sealed class CommitShaTests
{
    [Theory]
    [InlineData(40)]
    [InlineData(64)]
    public void Should_Keep_The_Value_When_The_Id_Is_Full(int length)
    {
        var value = new string('a', length);

        Assert.Equal(value, CommitSha.Parse(value).Value);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("14bdea7")]
    [InlineData("HEAD")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    [InlineData("--upload-pack=aaaaaaaaaaaaaaaaaaaaaaaaaa")]
    public void Should_Refuse_When_The_Id_Is_Not_A_Full_Hash(string? value) =>
        Assert.False(CommitSha.TryParse(value, out _));

    [Fact]
    public void Should_Throw_When_The_Id_Was_Never_Set() =>
        Assert.Throws<InvalidOperationException>(() => default(CommitSha).Value);
}
