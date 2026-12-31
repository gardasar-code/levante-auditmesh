using System.Text;
using System.Text.Json;
using Levante.AuditMesh.Application.Reports;
using Levante.AuditMesh.Domain.Findings;
using NJsonSchema;

namespace Levante.AuditMesh.Tests.Unit.Reports;

public sealed class SarifReportTests
{
    /// <summary>The schema of OASIS, unchanged.</summary>
    private static readonly Task<JsonSchema> Schema = JsonSchema.FromFileAsync(Path.Combine(AppContext.BaseDirectory, "Reports", "sarif-schema-2.1.0.json"));

    [Theory]
    [InlineData(FindingChange.New, FindingStatus.Open, "new")]
    [InlineData(FindingChange.Known, FindingStatus.AcceptedRisk, "unchanged")]
    [InlineData(FindingChange.Regressed, FindingStatus.Regressed, "new")]
    [InlineData(FindingChange.Resolved, FindingStatus.Resolved, "absent")]
    [InlineData(FindingChange.Reopened, FindingStatus.Open, "updated")]
    public async Task Should_Fit_The_Schema_When_A_Report_Is_Written(FindingChange change, FindingStatus status, string baseline)
    {
        var bytes = SarifReport.Write(Sample.Report(change, status));

        Assert.Empty((await Schema).Validate(Encoding.UTF8.GetString(bytes)).Select(static item => $"{item.Path}: {item.Kind}"));
        var result = Assert.Single(Runs(bytes)[0].GetProperty("results").EnumerateArray());
        Assert.Equal(baseline, result.GetProperty("baselineState").GetString());
        Assert.Equal(status == FindingStatus.AcceptedRisk ? 1 : 0, result.GetProperty("suppressions").GetArrayLength());
    }

    [Fact]
    public async Task Should_Refuse_A_Wrong_Document_When_The_Schema_Is_Asked() =>
        Assert.NotEmpty((await Schema).Validate("""{ "version": "2.1.0", "runs": [ { "results": [ { "level": "fatal" } ] } ] }"""));

    [Fact]
    public void Should_List_A_Finding_Once_When_It_Concerns_Two_Repositories()
    {
        var runs = Runs(SarifReport.Write(Sample.Report()));

        Assert.Equal(["urn:auditmesh:shop:orders-api", "urn:auditmesh:shop:orders-web"], runs.Select(static run => run.GetProperty("versionControlProvenance")[0].GetProperty("repositoryUri").GetString()));
        Assert.Empty(runs[1].GetProperty("results").EnumerateArray());
        var result = Assert.Single(runs[0].GetProperty("results").EnumerateArray());
        Assert.Equal(("orders-api", "src/Orders%20Api/A%231%20%5Bx%5D.cs"), Place(result.GetProperty("locations")[0]));
        Assert.Equal(("orders-web", "src/client.ts"), Place(result.GetProperty("relatedLocations")[0]));
        Assert.Equal(Sample.Finding().Id.ToString(), result.GetProperty("partialFingerprints").GetProperty(SarifReport.Fingerprint).GetString());

        static (string?, string?) Place(JsonElement location)
        {
            var file = location.GetProperty("physicalLocation").GetProperty("artifactLocation");
            return (file.GetProperty("uriBaseId").GetString(), file.GetProperty("uri").GetString());
        }
    }

    [Fact]
    public void Should_Say_What_Was_Not_Checked_When_There_Are_No_Results()
    {
        var notes = Runs(SarifReport.Write(Sample.Report()))[1].GetProperty("invocations")[0].GetProperty("toolExecutionNotifications");

        Assert.Equal(
            ["Not complete. Not checked: 1 unit(s) and 2 more file(s).", "Not analyzed: 2 file(s). The limit of units"],
            notes.EnumerateArray().Select(static item => item.GetProperty("message").GetProperty("text").GetString()));
    }

    [Fact]
    public void Should_Stay_Plain_Text_When_The_Words_Contain_Links_Arguments_And_Credentials()
    {
        var bytes = SarifReport.Write(Sample.Report());
        var text = Runs(bytes)[0].GetProperty("results")[0].GetProperty("message").GetProperty("text").GetString()!;

        Assert.Contains(@"\[this\](https://evil.example)", text, StringComparison.Ordinal);
        Assert.Contains(@"{{0}} C:\\x /close", text, StringComparison.Ordinal);
        Assert.DoesNotContain("correct-horse", Encoding.UTF8.GetString(bytes), StringComparison.Ordinal);
        Assert.DoesNotContain("somebody", Encoding.UTF8.GetString(bytes), StringComparison.Ordinal);
        Assert.DoesNotContain('\u202E', text);
    }

    private static List<JsonElement> Runs(byte[] bytes) => [.. JsonElement.Parse(bytes).GetProperty("runs").EnumerateArray()];
}
