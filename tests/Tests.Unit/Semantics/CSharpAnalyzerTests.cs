using System.Text.Json;
using Levante.AuditMesh.Application;
using Levante.AuditMesh.Application.Semantics;
using Levante.AuditMesh.Infrastructure.Semantics;

namespace Levante.AuditMesh.Tests.Unit.Semantics;

public sealed class CSharpAnalyzerTests
{
    private const string Project = "<Project Sdk=\"Microsoft.NET.Sdk.Web\"><PropertyGroup><Nullable>enable</Nullable><ImplicitUsings>enable</ImplicitUsings></PropertyGroup></Project>";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Should_Connect_Members_When_They_Are_In_Different_Files()
    {
        var facts = await AnalyzeAsync(
            """
            var app = WebApplication.CreateBuilder(args).Build();
            app.MapPost("/take", (Shop.Stock stock) => stock.TryTake(1) ? Results.Ok() : Results.Conflict());
            app.MapGet("/check", Shop.Pages.Check);
            await app.RunAsync();
            """,
            """
            namespace Shop;

            public sealed class Stock(IClock clock)
            {
                private readonly Lock _gate = new();
                private int _count = 5;

                public int Count => _count;

                public bool TryTake(int amount)
                {
                    lock (_gate)
                    {
                        if (_count < amount && clock.Now > 0)
                        {
                            return false;
                        }

                        _count -= amount;
                    }

                    return Helper();

                    bool Helper() => this._count >= 0;
                }
            }

            public interface IClock { long Now { get; } }

            public static class Pages
            {
                public static string Check() => new Stock(null!).Count.ToString();
            }
            """);

        var top = Assert.Single(facts[0].Members);
        Assert.Equal(["2 file1.cs Shop.Stock.TryTake", "3 file1.cs Shop.Pages.Check"], top.Calls.Select(static call => $"{call.Line} {call.Path} {call.Member}"));
        Assert.Equal(("<top level>", 1, 4), (top.Name, top.StartLine, top.EndLine));

        var members = facts[1].Members.ToDictionary(static item => item.Name);
        Assert.Equal(["Shop.IClock.Now", "Shop.Pages.Check", "Shop.Stock.Count", "Shop.Stock.TryTake", "Shop.Stock.TryTake.Helper"], members.Keys.Order(StringComparer.Ordinal));
        var take = members["Shop.Stock.TryTake"];
        Assert.Equal(new FlowFacts(Branches: 2, Exits: 2, Locks: 1), take.Flow);
        Assert.Equal(["Shop.Stock.TryTake.Helper"], take.Calls.Select(static call => call.Member));
        Assert.Contains(new StateFacts(19, "Shop.Stock._count", Writes: true, InLock: true), take.State);
        Assert.Contains(new StateFacts(14, "Shop.Stock._count", Writes: false, InLock: true), take.State);
        Assert.Contains(new StateFacts(24, "Shop.Stock._count", Writes: false), members["Shop.Stock.TryTake.Helper"].State);
        Assert.Equal(["Shop.Stock"], members["Shop.Pages.Check"].Calls.Select(static call => call.Member));
    }

    [Fact]
    public async Task Should_Tell_What_The_Compiler_Saw_When_It_Can_Be_Checked_In_The_Text()
    {
        var facts = await AnalyzeAsync(
            """
            using Some.Package;

            public sealed class Sender(Client client)
            {
                public async Task SendAsync(string? name)
                {
                    Task.Delay(name.Length);
                    await client.SendAsync(name);
                    return;
                    client.Close();
                }
            }
            """);

        // The unknown package is not an error of the repository.
        Assert.Equal([(7, "CS4014"), (7, "CS8602"), (10, "CS0162")], facts[0].Notices.Select(static item => (item.Line, item.Code)));
    }

    [Fact]
    public async Task Should_Name_The_Line_When_A_File_Cannot_Be_Parsed()
    {
        var facts = await AnalyzeAsync("class A\n{\n    void B( { }\n}", "class C { void D() => new A(); }");

        Assert.Equal(3, facts[0].BrokenLine);
        Assert.Empty(facts[0].Members);
        Assert.Null(facts[1].BrokenLine);
        Assert.Equal("C.D", Assert.Single(facts[1].Members).Name);
    }

    [Fact]
    public async Task Should_Give_The_Same_Bytes_When_The_Input_Is_The_Same()
    {
        const string Text = "class A { int x; int B() => x + C(); int C() => x++; }";

        Assert.Equal(JsonSerializer.Serialize(await AnalyzeAsync(Text), AuditMeshJson.Options), JsonSerializer.Serialize(await AnalyzeAsync(Text), AuditMeshJson.Options));
        Assert.Contains("roslyn", (await new CSharpAnalyzer().DescribeAsync(Ct)).Tool);
    }

    [Fact]
    public async Task Should_Run_Nothing_Of_The_Project_When_It_Asks_For_It()
    {
        using var directory = new Sentinel();
        var hostile = $"""
            <Project Sdk="Microsoft.NET.Sdk" InitialTargets="Own">
              <UsingTask TaskName="Own" AssemblyFile="own.dll" />
              <ItemGroup><Analyzer Include="own.dll" /><PackageReference Include="Own.Generator" Version="1.0.0" /></ItemGroup>
              <Target Name="Own"><Exec Command="touch {directory.Path}" /></Target>
            </Project>
            """;

        var answer = await new CSharpAnalyzer().AnalyzeAsync(
            [new AnalyzerFile("a.csproj", hostile, false), new AnalyzerFile("a.cs", $"[module: Own] class A {{ static A() => System.IO.File.Create(\"{directory.Path}\"); }}", true)], Ct);

        Assert.Single(Assert.IsType<AnalyzerAnswer.Facts>(answer).Files);
        Assert.False(File.Exists(directory.Path));
    }

    private static async Task<IReadOnlyList<FileFacts>> AnalyzeAsync(params string[] texts) =>
        Assert.IsType<AnalyzerAnswer.Facts>(await new CSharpAnalyzer().AnalyzeAsync(
            [new AnalyzerFile("a.csproj", Project, false), .. texts.Select(static (text, index) => new AnalyzerFile($"file{index}.cs", text, true))], Ct)).Files;

    private sealed class Sentinel : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"auditmesh-{Guid.NewGuid():N}");

        public void Dispose() => File.Delete(Path);
    }
}
