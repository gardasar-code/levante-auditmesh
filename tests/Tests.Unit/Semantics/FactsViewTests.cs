using System.Text.Json;
using Levante.AuditMesh.Application;
using Levante.AuditMesh.Application.Semantics;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Findings;
using Levante.AuditMesh.Infrastructure.Semantics;

namespace Levante.AuditMesh.Tests.Unit.Semantics;

public sealed class FactsViewTests
{
    private static readonly RepositoryId Api = RepositoryId.Parse("orders-api");

    [Fact]
    public void Should_Show_Callers_From_Other_Modules_When_Only_One_File_Is_A_Subject()
    {
        var view = Render(
            [
                Module("core", File("core/A.cs", Member("A.Do"))),
                Module("api", File("api/B.cs", Member("B.Run", new PlaceFacts(12, "core/A.cs", "A.Do")))),
            ],
            "core/A.cs");

        var file = Assert.Single(view.GetProperty("files").EnumerateArray());
        Assert.Equal(("core/A.cs", "tool 1"), (file.GetProperty("path").GetString(), file.GetProperty("tool").GetString()));
        Assert.Equal("api/B.cs:12 B.Run", file.GetProperty("members")[0].GetProperty("calledBy")[0].GetString());
        Assert.Equal(0, view.GetProperty("omitted").GetInt32());
    }

    /// <summary>A name that is a slug by its type was reported as a path, because nobody saw the type.</summary>
    [Fact]
    public void Should_Find_The_Types_And_The_Callers_When_A_Place_Is_Checked()
    {
        CodeFacts[] facts =
        [
            Module("domain", File("domain/SecretRef.cs", Member("SecretRef.Name"), Member("SecretRef.TryParse")), File("domain/Other.cs", Member("Other.Name"))),
            Module("api", File("api/FileSecrets.cs",
                Member("FileSecrets.Find", new PlaceFacts(3, "api/Reader.cs", "Reader.Read")) with { State = [new StateFacts(2, "SecretRef.Name", Writes: false)] },
                Member("FileSecrets.Other", new PlaceFacts(20, "api/Unrelated.cs", "Unrelated.Do")) with { StartLine = 20, EndLine = 25 })),
            Module("web", File("web/Client.cs", Member("Client.Send", new PlaceFacts(4, "api/FileSecrets.cs", "FileSecrets.Find"))), File("tests/SecretsTests.cs", Member("SecretsTests.Finds", new PlaceFacts(4, "api/FileSecrets.cs", "FileSecrets.Find")))),
        ];

        var related = FactsView.Related(facts, [new EvidenceAnchor { Repository = Api, Commit = CommitSha.Parse(new string('a', 40)), Path = "api/FileSecrets.cs", StartLine = 2, EndLine = 3, Sha256 = "x" }]);

        Assert.Equal(["domain/SecretRef.cs", "api/Reader.cs", "web/Client.cs"], related);
    }

    [Fact]
    public void Should_Say_How_Much_Is_Missing_When_The_Facts_Do_Not_Fit()
    {
        var view = FactsView.Create([Module("a", File("a/A.cs", [.. Enumerable.Range(0, 1000).Select(static index => Member($"A.Member{index}"))]))], static _ => ["a/A.cs"]);

        var bytes = JsonSerializer.SerializeToUtf8Bytes(view, AuditMeshJson.Options);
        var json = JsonSerializer.Deserialize<JsonElement>(bytes);
        Assert.InRange(bytes.Length, FactsView.MaxBytes / 2, FactsView.MaxBytes + 4096);
        Assert.Equal(1000, json.GetProperty("omitted").GetInt32() + json.GetProperty("files")[0].GetProperty("members").GetArrayLength());
    }

    [Fact]
    public void Should_Be_Absent_When_Nothing_Is_Known_About_The_Files() =>
        Assert.Null(FactsView.Create([Module("a", File("a/A.cs"))], static _ => ["b/B.cs"]));

    [Theory]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("done")]
    [InlineData("""{"path":"a.ts","members":[],"command":"rm"}""")]
    [InlineData("""{"path":"a.ts"}{"path":"b.ts"}""")]
    [InlineData("{\"path\":\"a.ts\"}\n{\"path\":\"a.ts\"}")]
    public void Should_Not_Believe_The_Sandbox_When_The_Form_Is_Wrong(string output) =>
        Assert.IsType<AnalyzerAnswer.Unavailable>(TypeScriptAnalyzer.Read(output));

    private static JsonElement Render(IReadOnlyList<CodeFacts> facts, params string[] subjects) =>
        JsonSerializer.SerializeToElement(FactsView.Create(facts, _ => subjects), AuditMeshJson.Options);

    private static CodeFacts Module(string path, params FileFacts[] files) =>
        new() { SchemaVersion = CodeFacts.CurrentVersion, Repository = Api, Module = path, Tool = "tool 1", Files = files };

    private static FileFacts File(string path, params MemberFacts[] members) => new() { Path = path, Members = members };

    private static MemberFacts Member(string name, params PlaceFacts[] calls) => new() { Name = name, StartLine = 1, EndLine = 9, Calls = calls };
}
