using System.Text;
using System.Text.Json;
using Levante.AuditMesh.Application.Alerts;
using Levante.AuditMesh.Domain;

namespace Levante.AuditMesh.Tests.Unit.Alerts;

public sealed class SarifReaderTests
{
    private const string Place = """{ "physicalLocation": { "artifactLocation": { "uri": "src/A.cs" }, "region": { "startLine": 4, "endLine": 6 } } }""";

    private static readonly CommitSha Commit = CommitSha.Parse(new string('a', 40));

    [Fact]
    public void Should_Keep_One_Alert_When_The_Tool_Repeats_It()
    {
        var run = Single($$"""{ "ruleId": "X1", "level": "error", "message": { "text": "First." }, "locations": [{{Place}}] }, { "ruleId": "X1", "message": { "text": "Again." }, "locations": [{{Place}}] }""");

        Assert.Equal((2, 1), (run.Total, run.Duplicates));
        Assert.Equal(new Alert { Tool = "lint", Rule = "X1", Level = AlertLevel.Error, Path = "src/A.cs", StartLine = 4, EndLine = 6, Message = "First." }, Assert.Single(run.Alerts));
        Assert.Equal("2.1", run.Version);
    }

    [Theory]
    [InlineData("\"kind\": \"pass\"")]
    [InlineData("\"level\": \"none\"")]
    [InlineData("\"baselineState\": \"absent\"")]
    [InlineData("\"suppressions\": [{ \"kind\": \"inSource\" }]")]
    public void Should_Ignore_The_Result_When_The_Tool_Does_Not_Insist(string property) =>
        Assert.Equal((1, 0), Count(Single($$"""{ "ruleId": "X1", {{property}}, "message": { "text": "t" }, "locations": [{{Place}}] }"""), static run => run.Ignored));

    [Fact]
    public void Should_Keep_The_Result_When_Its_Suppression_Was_Not_Accepted() => Assert.Single(
        Single($$"""{ "ruleId": "X1", "suppressions": [{ "kind": "external", "status": "underReview" }], "message": { "text": "t" }, "locations": [{{Place}}] }""").Alerts);

    [Theory]
    [InlineData("../other/A.cs")]
    [InlineData("src/%2e%2e/%2e%2e/A.cs")]
    [InlineData("/etc/passwd")]
    [InlineData("C:\\\\work\\\\A.cs")]
    [InlineData("https://example.com/A.cs")]
    [InlineData("file:///elsewhere/src/A.cs")]
    [InlineData("src//A.cs")]
    [InlineData("src/A%0A.cs")]
    [InlineData("")]
    public void Should_Not_Use_The_Result_When_Its_Path_Is_Not_In_The_Repository(string uri) =>
        Assert.Equal((1, 0), Count(Single(Result(uri), root: "/checkout"), static run => run.Unusable));

    [Theory]
    [InlineData("./src/My%20File.cs", null, "src/My File.cs")]
    [InlineData("src\\\\A.cs", null, "src/A.cs")]
    [InlineData("file:///home/ci/repo/src/A.cs", "/home/ci/repo", "src/A.cs")]
    [InlineData("file:///D:/ci/repo/src/A.cs", "D:\\ci\\repo\\", "src/A.cs")]
    [InlineData("D:\\\\ci\\\\repo\\\\src\\\\A.cs", "D:\\ci\\repo", "src/A.cs")]
    public void Should_Find_The_Path_When_A_Tool_Writes_It_In_Its_Own_Way(string uri, string? root, string path) =>
        Assert.Equal(path, Assert.Single(Single(Result(uri), root: root).Alerts).Path);

    [Fact]
    public void Should_Resolve_Numbers_When_Rules_Texts_And_Files_Are_Listed_Once()
    {
        var run = Read("""
            {
              "version": "2.1.0",
              "runs": [{
                "tool": {
                  "driver": { "name": "lint", "rules": [{ "id": "X1", "defaultConfiguration": { "level": "note" }, "messageStrings": { "default": { "text": "'{0}' is not {1}{9}." } } }] },
                  "extensions": [{ "name": "pack", "rules": [{ "id": "other" }, { "id": "P2", "shortDescription": { "text": "From the pack" } }] }]
                },
                "originalUriBaseIds": { "PART": { "uri": "services/api/" }, "SRCROOT": { "uri": "file:///home/ci/repo/" } },
                "artifacts": [{ "location": { "uri": "A.cs", "uriBaseId": "PART" } }, { "location": { "uri": "B.cs", "uriBaseId": "SRCROOT" } }],
                "results": [
                  { "ruleIndex": 0, "message": { "id": "default", "arguments": ["name", "used"] }, "locations": [{ "physicalLocation": { "artifactLocation": { "index": 0 }, "region": { "startLine": 2 } } }] },
                  { "rule": { "index": 1, "toolComponent": { "index": 0 } }, "message": {}, "locations": [{ "physicalLocation": { "artifactLocation": { "index": 1 }, "region": { "startLine": 3 } } }] },
                  { "ruleIndex": 7, "message": { "text": "t" }, "locations": [{ "physicalLocation": { "artifactLocation": { "index": 9 }, "region": { "startLine": 3 } } }] }
                ]
              }]
            }
            """).Runs[0];

        Assert.Equal(
            [("X1", AlertLevel.Note, "services/api/A.cs", 2, "'name' is not used{9}."), ("P2", AlertLevel.Warning, "B.cs", 3, "From the pack")],
            run.Alerts.Select(static item => (item.Rule, item.Level, item.Path, item.EndLine, item.Message)));
        Assert.Equal(1, run.Unusable);
    }

    [Fact]
    public void Should_Clean_The_Text_When_It_Holds_A_Credential_Or_Hidden_Symbols()
    {
        var alert = Assert.Single(Single(Result("src/A.cs", $"password=Hunter2Hunter2Hunter2 \\u202e\\u0000{new string('x', 900)}")).Alerts);

        Assert.DoesNotContain("Hunter2", alert.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(alert.Message, static symbol => char.IsControl(symbol) || symbol == '\u202e');
        Assert.True(alert.Message.Length <= 500);
    }

    [Theory]
    [InlineData("", "not valid JSON")]
    [InlineData("[]", "2.1.0")]
    [InlineData("""{ "version": "2.0.0", "runs": [] }""", "2.1.0")]
    [InlineData("""{ "version": "2.1.0", "runs": [] }""", "1 to 20 runs")]
    [InlineData("""{ "version": "2.1.0", "runs": "none" }""", "1 to 20 runs")]
    [InlineData("""{ "version": "2.1.0", "runs": [{ "tool": { "driver": { "name": "\ud800" } } }] }""", "not valid JSON")]
    public void Should_Refuse_The_File_When_It_Is_Not_Sarif(string text, string reason)
    {
        var (runs, problem) = Read(text);

        Assert.Empty(runs);
        Assert.Contains(reason, problem, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{ "tool": { "driver": {} } }""", "no name")]
    [InlineData("""{ "tool": { "driver": { "name": "lint" } }, "versionControlProvenance": [{ "revisionId": "bbbbbbbbbbbb" }] }""", "another commit")]
    [InlineData("""{ "tool": { "driver": { "name": "lint" } }, "invocations": [{ "executionSuccessful": false }] }""", "has failed")]
    public void Should_Use_Nothing_When_The_Run_Is_Not_What_It_Should_Be(string run, string reason) =>
        Assert.Contains(reason, Assert.Single(Read($$"""{ "version": "2.1.0", "runs": [{{run}}] }""").Runs).Problem, StringComparison.Ordinal);

    [Fact]
    public void Should_Join_The_Runs_When_A_Tool_Has_One_For_Each_Language()
    {
        var results = Result("src/A.cs");
        var tool = """ "tool": { "driver": { "name": "lint" } }, "versionControlProvenance": [{ "revisionId": "aaaaaaaaaaaa" }] """;

        var run = Assert.Single(Read($$"""{ "version": "2.1.0", "runs": [{ {{tool}}, "results": [{{results}}] }, { {{tool}}, "results": [{{results}}, {{Result("web/a.ts")}}] }] }""").Runs);
        var broken = Assert.Single(Read($$"""{ "version": "2.1.0", "runs": [{ {{tool}}, "results": [{{results}}] }, { {{tool}}, "invocations": [{ "executionSuccessful": false }] }] }""").Runs);

        Assert.Equal((3, 2, 1), (run.Total, run.Alerts.Count, run.Duplicates));
        Assert.Empty(broken.Alerts);
        Assert.NotNull(broken.Problem);
    }

    [Fact]
    public void Should_Leave_The_Notes_Out_When_There_Is_No_Room_For_All()
    {
        var alerts = Enumerable.Range(1, 200).Select(static line => new Alert
        {
            Tool = "lint",
            Rule = "X1",
            Level = line == 200 ? AlertLevel.Error : AlertLevel.Note,
            Path = "src/A.cs",
            StartLine = line,
            EndLine = line,
            Message = new string('x', 400),
        }).ToList();

        var text = JsonSerializer.Serialize(AlertsView.Create(RepositoryId.Parse("orders-api"), alerts), Application.AuditMeshJson.Options);

        using var json = JsonDocument.Parse(text);
        var items = json.RootElement.GetProperty("items");
        Assert.Equal("200-200", items[0].GetProperty("lines").GetString());
        Assert.Equal(200, items.GetArrayLength() + json.RootElement.GetProperty("omitted").GetInt32());
        Assert.InRange(text.Length, 1, AlertsView.MaxBytes + 1024);
        Assert.Null(AlertsView.Create(RepositoryId.Parse("orders-api"), []));
    }

    private static string Result(string uri, string message = "t") =>
        $$"""{ "ruleId": "X1", "message": { "text": "{{message}}" }, "locations": [{ "physicalLocation": { "artifactLocation": { "uri": "{{uri}}" }, "region": { "startLine": 1 } } }] }""";

    private static (int, int) Count(SarifRun run, Func<SarifRun, int> part) => (part(run), run.Alerts.Count);

    private static SarifRun Single(string results, string? root = null) => Assert.Single(Read(
        $$"""{ "version": "2.1.0", "runs": [{ "tool": { "driver": { "name": "lint", "version": "2.1" } }, "results": [{{results}}] }] }""", root).Runs);

    private static (IReadOnlyList<SarifRun> Runs, string? Problem) Read(string text, string? root = null) => SarifReader.Read(Encoding.UTF8.GetBytes(text), Commit, root);
}
