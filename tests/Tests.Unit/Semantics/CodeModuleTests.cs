using Levante.AuditMesh.Application.Planning;
using Levante.AuditMesh.Application.Semantics;

namespace Levante.AuditMesh.Tests.Unit.Semantics;

public sealed class CodeModuleTests
{
    private static readonly ProjectFile[] Projects =
    [
        new("Directory.Build.props", "p0", "<Project />"),
        new("src/Api/Api.csproj", "p1", """<ProjectReference Include="..\Core\Core.csproj" /><ProjectReference Include='../../../outside/X.csproj' />"""),
        new("src/Core/Core.csproj", "p2", """<ProjectReference Include="../Api/Api.csproj" />"""),
        new("web/package.json", "p3", "{}"),
        new("web/tsconfig.json", "p4", "{}"),
        new("web/tools/tsconfig.json", "p5", "{}"),
    ];

    [Fact]
    public void Should_Take_The_Nearest_Project_When_Files_Are_Split()
    {
        var modules = Split(Source("src/Api/A.cs"), Source("src/Api/Deep/B.cs"), Source("src/Core/C.cs"), Source("scripts/D.cs"), Source("web/src/e.ts"));

        Assert.Equal([("", "scripts/D.cs"), ("src/Api", "src/Api/A.cs src/Api/Deep/B.cs"), ("src/Core", "src/Core/C.cs"), ("web", "web/src/e.ts")],
            modules.Select(static item => (item.Path, string.Join(' ', item.Files.Select(static file => file.Path)))));
        // Projects that refer to each other are taken once, and a path out of the repository leads nowhere.
        Assert.Equal(["src/Core/C.cs"], modules[1].References.Select(static file => file.Path));
        Assert.Equal(["Directory.Build.props", "src/Api/Api.csproj"], modules[1].Projects.Select(static file => file.Path));
        Assert.Equal(["web/tsconfig.json"], modules[3].Projects.Select(static file => file.Path));
    }

    [Fact]
    public void Should_Change_The_Hash_Only_When_Something_The_Compiler_Reads_Changes()
    {
        SourceFile[] files = [Source("src/Api/A.cs"), Source("src/Core/C.cs"), Source("scripts/D.cs")];
        var before = Split(files)[1].Hash("tool 1");

        Assert.Equal(before, Split([.. files.Reverse()])[1].Hash("tool 1"));
        Assert.Equal(before, Split(files[0], files[1], files[2] with { ObjectId = "other" })[1].Hash("tool 1"));
        Assert.NotEqual(before, Split(files)[1].Hash("tool 2"));
        Assert.NotEqual(before, Split(files[0], files[1] with { ObjectId = "other" }, files[2])[1].Hash("tool 1"));
        Assert.NotEqual(before, CodeModule.Split(files, [Projects[0] with { ObjectId = "other" }, .. Projects[1..]])[1].Hash("tool 1"));
    }

    private static IReadOnlyList<CodeModule> Split(params SourceFile[] files) => CodeModule.Split(files, Projects);

    private static SourceFile Source(string path) => new(path, $"id of {path}", 10, FileClassifier.LanguageOf(path)!.Value, 0);
}
