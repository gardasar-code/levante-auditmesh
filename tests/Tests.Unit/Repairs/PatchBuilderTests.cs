using System.Text;
using Levante.AuditMesh.Application.Agents;
using Levante.AuditMesh.Application.Repairs;

namespace Levante.AuditMesh.Tests.Unit.Repairs;

/// <summary>Whatever an agent answers, a patch is a few visible lines of source files it was shown.</summary>
public sealed class PatchBuilderTests
{
    private const string Text = "one\ntwo\nthree\nfour\nfive\nsix\nseven\neight\nnine\nten\neleven\ntwelve\n";

    [Fact]
    public void Should_Change_Only_The_Named_Lines_When_The_Edits_Are_Acceptable()
    {
        var file = Assert.Single(Build(Text, new RepairEdit("src/a.ts", 11, 11, []), new RepairEdit("src/a.ts", 2, 2, ["two", "2.5"])));

        Assert.Equal("one\ntwo\n2.5\nthree\nfour\nfive\nsix\nseven\neight\nnine\nten\ntwelve\n", Encoding.UTF8.GetString(file.Content.Span));
        Assert.Equal(
            """
            --- a/src/a.ts
            +++ b/src/a.ts
            @@ -1,5 +1,6 @@
             one
            -two
            +two
            +2.5
             three
             four
             five
            @@ -8,5 +9,4 @@
             eight
             nine
             ten
            -eleven
             twelve

            """.ReplaceLineEndings("\n"),
            file.Diff);
    }

    [Fact]
    public void Should_Show_One_Part_When_The_Edits_Are_Close()
    {
        var file = Assert.Single(Build(Text, new RepairEdit("src/a.ts", 2, 2, ["2"]), new RepairEdit("src/a.ts", 6, 6, ["6"])));

        Assert.Single(file.Diff.Split('\n'), static line => line.StartsWith("@@", StringComparison.Ordinal));
        Assert.Contains("@@ -1,9 +1,9 @@", file.Diff, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("\uFEFFone\r\ntwo\r\n", "\uFEFFone\r\n2\r\n")]
    [InlineData("one\ntwo", "one\n2")]
    [InlineData("one\r\ntwo", "one\r\n2")]
    public void Should_Keep_The_Bytes_Of_The_File_When_It_Has_Its_Own_Line_Breaks(string before, string after) =>
        Assert.Equal(Encoding.UTF8.GetBytes(after), Assert.Single(Build(before, new RepairEdit("src/a.ts", 2, 2, ["2"]))).Content.ToArray());

    [Fact]
    public void Should_Name_Contents_Like_Git_When_It_Calculates_Their_Ids()
    {
        Assert.Equal("ce013625030ba8dba906f756967f9e9ca394464a", PatchBuilder.ObjectId("hello\n"u8, 40));
        Assert.Equal(64, PatchBuilder.ObjectId("hello\n"u8, 64).Length);
    }

    [Theory]
    [InlineData(3, 2, "x")]
    [InlineData(0, 1, "x")]
    [InlineData(13, 13, "x")]
    [InlineData(2, 2, "two")]
    [InlineData(2, 2, "a\nb")]
    [InlineData(2, 2, "a\rb")]
    [InlineData(2, 2, "/* \u202E hidden */")]
    [InlineData(2, 2, "a\u200Bb")]
    [InlineData(2, 2, "a\u2028b")]
    [InlineData(2, 2, "\uD800")]
    [InlineData(2, 2, "const { id, \u3164 } = query;")]
    [InlineData(2, 2, "a\uFFA0")]
    [InlineData(2, 2, "a\u115F")]
    [InlineData(2, 2, "a\uFE0F")]
    [InlineData(2, 2, "a\U000E0100")]
    [InlineData(2, 2, "a\u2800b")]
    [InlineData(2, 2, "a\u00A0b")]
    [InlineData(2, 2, "a\u3000b")]
    [InlineData(2, 2, "const password = 'canary-value-1';")]
    public void Should_Refuse_When_An_Edit_Is_Not_What_A_Reviewer_Would_See(int start, int end, string line) =>
        Assert.Throws<MalformedAnswerException>(() => Build(Text, new RepairEdit("src/a.ts", start, end, [line])));

    [Fact]
    public void Should_Allow_Words_In_Other_Languages_When_Everybody_Can_See_Them() =>
        Assert.Contains("// Заказ, 注文, café", Assert.Single(Build(Text, new RepairEdit("src/a.ts", 2, 2, ["// Заказ, 注文, café"]))).Diff, StringComparison.Ordinal);

    [Fact]
    public void Should_Refuse_When_Edits_Overlap_Or_Are_Too_Many()
    {
        Assert.Throws<MalformedAnswerException>(() => Build(Text, new RepairEdit("src/a.ts", 2, 4, ["x"]), new RepairEdit("src/a.ts", 4, 5, ["y"])));
        Assert.Throws<MalformedAnswerException>(() => Build(Text, new RepairEdit("src/a.ts", 2, 2, [.. Enumerable.Repeat("x", PatchBuilder.MaxLines)])));
        Assert.Throws<MalformedAnswerException>(() => Build(Text, new RepairEdit("src/a.ts", 1, int.MaxValue, []), new RepairEdit("src/a.ts", 1, int.MaxValue, [])));
        Assert.Throws<MalformedAnswerException>(() => Build(Text));
        Assert.Throws<MalformedAnswerException>(() => Build(Text, new RepairEdit("src/other.ts", 1, 1, ["x"])));
    }

    [Theory]
    [InlineData("one\r\ntwo\nthree\n")]
    [InlineData("one\rtwo\nthree\n")]
    public void Should_Refuse_When_The_Line_Breaks_Are_Mixed(string text) =>
        Assert.Throws<MalformedAnswerException>(() => Build(text, new RepairEdit("src/a.ts", 1, 1, ["x"])));

    [Fact]
    public void Should_Refuse_When_The_File_Is_Not_The_Named_One_Or_No_Text()
    {
        byte[] binary = [0xFF, 0xFE, 0x00, 0x0A];
        Assert.Throws<MalformedAnswerException>(() => PatchBuilder.Build(
            [new RepairEdit("a.ts", 1, 1, ["x"])], new Dictionary<string, (string, byte[])> { ["a.ts"] = (PatchBuilder.ObjectId(binary, 40), binary) }, null));
        Assert.Throws<MalformedAnswerException>(() => PatchBuilder.Build(
            [new RepairEdit("a.ts", 1, 1, ["x"])], new Dictionary<string, (string, byte[])> { ["a.ts"] = (new string('a', 40), "one\n"u8.ToArray()) }, null));
    }

    [Fact]
    public void Should_Neither_Change_Nor_Show_A_Credential_When_The_File_Has_One()
    {
        const string WithSecret = "one\nconst password = 'canary-value-1';\nthree\n";

        Assert.Throws<MalformedAnswerException>(() => Build(WithSecret, new RepairEdit("src/a.ts", 2, 2, ["x"])));
        var file = Assert.Single(Build(WithSecret, new RepairEdit("src/a.ts", 3, 3, ["3"])));
        Assert.DoesNotContain("canary", file.Diff, StringComparison.Ordinal);
        Assert.Contains("canary-value-1", Encoding.UTF8.GetString(file.Content.Span), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("src/a.ts", true)]
    [InlineData("src/orders.test.ts", false)]
    [InlineData("test/Orders.Tests/OrderTests.cs", false)]
    [InlineData("karma.conf.js", false)]
    [InlineData("build/Build.cs", false)]
    [InlineData("noxfile.py", false)]
    [InlineData("src/Orders/Service.cs", true)]
    [InlineData(".github/scripts/a.js", false)]
    [InlineData("web/.husky/a.js", false)]
    [InlineData("src/.eslintrc.js", false)]
    [InlineData("vite.config.ts", false)]
    [InlineData("Gulpfile.js", false)]
    [InlineData("setup.py", false)]
    [InlineData("package.json", false)]
    [InlineData("src/App.csproj", false)]
    [InlineData("Jenkinsfile", false)]
    [InlineData("deploy/run.sh", false)]
    [InlineData("tests/a.test.ts", false)]
    [InlineData("Tests/a.test.ts", false)]
    [InlineData("node_modules/x/index.js", false)]
    public void Should_Leave_Alone_What_A_Computer_Executes_By_Itself(string path, bool expected) => Assert.Equal(expected, PatchBuilder.IsAllowed(path, "tests"));

    [Theory]
    [InlineData("""{"schemaVersion":1,"feasible":true,"reason":"x","edits":[]}""")]
    [InlineData("""{"schemaVersion":1,"feasible":false,"reason":"x","edits":[{"path":"a.ts","startLine":1,"endLine":1,"lines":[]}]}""")]
    [InlineData("""{"schemaVersion":2,"feasible":false,"reason":"x","edits":[]}""")]
    [InlineData("""{"schemaVersion":1,"feasible":true,"reason":"x","edits":[{"path":"a.ts","startLine":1,"endLine":1,"lines":[null]}]}""")]
    public void Should_Refuse_When_The_Answer_Contradicts_Itself(string json) => Assert.Throws<MalformedAnswerException>(() => RepairProposal.Parse(json));

    private static IReadOnlyList<ChangedFile> Build(string text, params RepairEdit[] edits)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        return PatchBuilder.Build(edits, new Dictionary<string, (string, byte[])> { ["src/a.ts"] = (PatchBuilder.ObjectId(bytes, 40), bytes) }, "tests");
    }
}
