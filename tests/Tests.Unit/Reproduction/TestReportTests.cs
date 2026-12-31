using Levante.AuditMesh.Application.Agents;
using Levante.AuditMesh.Application.Reproduction;

namespace Levante.AuditMesh.Tests.Unit.Reproduction;

public sealed class TestReportTests
{
    private const string Failure = """<failure message="expected 1"/>""";

    [Theory]
    [InlineData("", Failure, TestOutcome.Reproduced)]
    [InlineData("", "", TestOutcome.NotReproduced)]
    [InlineData(Failure, Failure, TestOutcome.Inconclusive)]
    [InlineData(Failure, "", TestOutcome.Inconclusive)]
    [InlineData("<skipped/>", Failure, TestOutcome.Inconclusive)]
    [InlineData("", "<skipped/>", TestOutcome.Inconclusive)]
    [InlineData("", "<error message=\"no build\"/>", TestOutcome.Inconclusive)]
    public void Should_Count_A_Failure_Only_When_The_Control_Passed(string control, string defect, TestOutcome expected)
    {
        var report = TestReport.Read(
            $"""<?xml version="1.0"?><testsuites><testsuite name="s"><testcase name="control">{control}</testcase><testcase name="Orders.Tests.defect">{defect}</testcase></testsuite></testsuites>""");

        Assert.Equal(expected, TestReport.Judge(report, "control", "defect").Outcome);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Build FAILED.")]
    [InlineData("<html/>")]
    [InlineData("<testsuites><testcase name=\"control\"/>")]
    [InlineData("""<!DOCTYPE a [<!ENTITY x SYSTEM "file:///etc/passwd">]><testsuites>&x;</testsuites>""")]
    public void Should_Be_Inconclusive_When_The_Output_Is_Not_A_Report(string output)
    {
        var report = TestReport.Read(output);

        Assert.Null(report);
        Assert.Equal(TestOutcome.Inconclusive, TestReport.Judge(report, "control", "defect").Outcome);
    }

    [Fact]
    public void Should_Be_Inconclusive_When_A_Name_Is_Missing_Or_Repeated()
    {
        Assert.Equal(TestOutcome.Inconclusive, Judge("<testcase name=\"control\"/>"));
        // The code under test could write a second result for the same name.
        Assert.Equal(TestOutcome.Inconclusive, Judge($"<testcase name=\"control\"/><testcase name=\"defect\">{Failure}</testcase><testcase name=\"defect\"/>"));
        // Another test that only ends in the same letters.
        Assert.Equal(TestOutcome.Inconclusive, Judge($"<testcase name=\"control\"/><testcase name=\"nodefect\">{Failure}</testcase>"));

        static TestOutcome Judge(string cases) => TestReport.Judge(TestReport.Read($"<testsuite>{cases}</testsuite>"), "control", "defect").Outcome;
    }

    [Fact]
    public void Should_Clean_And_Cut_The_Message_When_A_Test_Fails()
    {
        var item = Assert.Single(TestReport.Read(
            $"""<testsuite><testcase name="a"><failure message="password = 'synthetic-canary-1' &#x1b;[31m {new string('x', 5000)}"/></testcase></testsuite>""")!);

        Assert.Equal((TestCaseResult.Failed, TestReport.MaxMessage), (item.Result, item.Message!.Length));
        Assert.DoesNotContain("synthetic-canary-1", item.Message);
        Assert.DoesNotContain('\u001b', item.Message);
    }

    [Theory]
    [InlineData("../run.sh")]
    [InlineData("a/b.ts")]
    [InlineData(".npmrc")]
    [InlineData("")]
    [InlineData(null)]
    public void Should_Refuse_The_Test_When_Its_File_Name_Leaves_The_Directory(string? name)
    {
        var json = $$"""{"schemaVersion":1,"feasible":true,"reason":"r","fileName":{{(name is null ? "null" : $"\"{name}\"")}},"code":"c","controlTest":"a","defectTest":"b"}""";

        Assert.Contains("fileName", Assert.Throws<MalformedAnswerException>(() => TestProposal.Parse(json)).Message);
    }

    [Fact]
    public void Should_Need_Two_Different_Tests_When_A_Test_Is_Possible()
    {
        Assert.Throws<MalformedAnswerException>(static () => TestProposal.Parse(
            """{"schemaVersion":1,"feasible":true,"reason":"r","fileName":"a.ts","code":"c","controlTest":"a","defectTest":"a"}"""));
        Assert.False(TestProposal.Parse("""{"schemaVersion":1,"feasible":false,"reason":"r","fileName":null,"code":null,"controlTest":null,"defectTest":null}""").Feasible);
    }
}
