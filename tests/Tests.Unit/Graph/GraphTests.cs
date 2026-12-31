using Levante.AuditMesh.Application.Graph;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Application.Sources;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Graph;
using Levante.AuditMesh.Domain.Runs;

namespace Levante.AuditMesh.Tests.Unit.Graph;

public sealed class GraphTests
{
    private const string Package = """
        <Project Sdk="Microsoft.NET.Sdk">
          <PropertyGroup><PackageId>Shop.Contracts</PackageId><Version>2.0.0</Version></PropertyGroup>
        </Project>
        """;

    [Theory]
    [InlineData("1.4.0", "2.0.0", VersionState.ConsumerOlder)]
    [InlineData("[1.4.0]", "1.4.0", VersionState.Same)]
    [InlineData("[1.4, 2.0)", "1.4.0", VersionState.Same)]
    [InlineData("2.0.0-beta.1", "2.0.0", VersionState.ConsumerOlder)]
    [InlineData("2.1.0", "2.0.0", VersionState.ConsumerNewer)]
    [InlineData("2.*", "2.0.0", VersionState.Unknown)]
    [InlineData("(1.0,2.0)", "2.0.0", VersionState.Unknown)]
    [InlineData(null, "2.0.0", VersionState.Unknown)]
    [InlineData("2.0.0", null, VersionState.Unknown)]
    [InlineData("99999999999.0", "2.0.0", VersionState.Unknown)]
    public void Should_Compare_Only_Known_Versions_When_A_Package_Is_Used(string? consumer, string? provider, VersionState expected) =>
        Assert.Equal(expected, PackageVersion.Compare(PackageVersion.LowestOf(consumer), PackageVersion.Parse(provider)));

    [Theory]
    [InlineData("/api/orders/{id:int}", "/api/orders/{}")]
    [InlineData("${base}/api/orders/${order.id}?full=1", "/api/orders/{}")]
    [InlineData("https://orders.example/API/Orders/", "/api/orders")]
    [InlineData("${url}", null)]
    [InlineData("", null)]
    public void Should_Give_One_Form_When_A_Route_Is_Written_By_Both_Sides(string route, string? expected) =>
        Assert.Equal(expected, ContractFacts.NormalizeRoute(route));

    [Theory]
    [InlineData("""<PackageReference Include="Shop.Contracts" Version="2.0.0" />""", "", VersionState.Same)]
    [InlineData("""<PackageReference Include="shop.contracts"><Version>1.0.0</Version></PackageReference>""", "", VersionState.ConsumerOlder)]
    [InlineData("""<PackageReference Include="Shop.Contracts" />""", "", VersionState.Same)]
    [InlineData("""<PackageReference Include="Shop.Contracts" VersionOverride="1.0.0" />""", "", VersionState.ConsumerOlder)]
    [InlineData("""<PackageReference Include="Shop.Contracts" Version="$(V)" />""", "<V>2.0.0</V>", VersionState.Same)]
    [InlineData("""<PackageReference Include="Shop.Contracts" Version="$(V)" />""", """<V Condition="'$(CI)' == 'true'">2.0.0</V>""", VersionState.Unknown)]
    [InlineData("""<PackageReference Include="Shop.Contracts" Version="$(V)" />""", "<V>$(V)</V>", VersionState.Unknown)]
    public void Should_Read_The_Version_Without_Evaluation_When_A_Project_Uses_A_Package(string reference, string properties, VersionState expected)
    {
        var edges = Build(
            Source("lib", ("src/Contracts/Contracts.csproj", Package)),
            Source(
                "app",
                ("Directory.Packages.props", """<Project><ItemGroup><PackageVersion Include="Shop.Contracts" Version="2.0.0" /></ItemGroup></Project>"""),
                ("src/App/App.csproj", $"<Project><PropertyGroup>{properties}</PropertyGroup><ItemGroup>{reference}</ItemGroup></Project>")));

        var edge = Assert.Single(edges);
        Assert.Equal(("app>lib/nuget/Shop.Contracts", expected, EdgeStrength.Strong), (edge.Key, edge.Version, edge.Strength));
        Assert.Equal(expected == VersionState.Same, edge.IsCurrent);
        Assert.Equal((Sha("app"), Sha("lib")), (edge.ConsumerCommit, edge.ProviderCommit));
    }

    [Fact]
    public void Should_Find_Every_Kind_Of_Package_When_Manifests_Are_Read()
    {
        var edges = Build(
            Source("sdk", ("Sdk/Shop.Sdk.csproj", "<Project><PropertyGroup><PackageId>Shop.Sdk</PackageId><Version>3.0.0</Version></PropertyGroup></Project>")),
            Source("ui", ("package.json", """{ "name": "@shop/ui", "version": "1.2.0" }""")),
            Source(
                "app",
                ("global.json", """{ "msbuild-sdks": { "Shop.Sdk": "3.0.0" } }"""),
                ("App.csproj", """<Project Sdk="Shop.Sdk" />"""),
                ("web/package.json", """{ "name": "app", "dependencies": { "@shop/ui": "^1.0.0" } }"""),
                ("web/package-lock.json", """{ "packages": { "node_modules/@shop/ui": { "version": "1.1.0" } } }""")));

        Assert.Equal(
            [("app>sdk/msbuildsdk/Shop.Sdk", VersionState.Same, "3.0.0"), ("app>ui/npm/@shop/ui", VersionState.ConsumerOlder, "1.1.0")],
            edges.Where(static edge => edge.Consumer is not null).Select(static edge => (edge.Key, edge.Version, edge.ConsumerVersion!)));
        Assert.Contains(edges, static edge => edge.Key == "?>app/npm/app" && edge.Note!.StartsWith("No consumer", StringComparison.Ordinal));
    }

    [Fact]
    public void Should_Say_What_Is_Unknown_When_A_Route_Is_Not_Enough()
    {
        const string server = """app.MapGet("/api/items/{id}", () => 1);""";
        var call = Source("web", ("src/items.ts", "export const load = (id: number) => fetch(`/api/items/${id}`);"));
        var one = Source("one", ("Program.cs", server));
        var two = Source("two", ("Program.cs", server));

        Assert.Equal((EdgeStrength.Weak, false), Describe(Assert.Single(Build(call, one))));
        Assert.All(Build(call, one, two), static edge => Assert.Equal((EdgeStrength.Unknown, false), Describe(edge)));
        var missing = Assert.Single(Build(call));
        Assert.Equal((null, "web>?/http/GET /api/items/{}"), (missing.Provider, missing.Key));

        var declared = Build([Link("two", "web")], call, one, two);
        Assert.Equal((EdgeStrength.Strong, true), Describe(declared.Single(static edge => edge.Consumer is not null)));
        Assert.Equal("two", declared.Single(static edge => edge.Consumer is not null).Provider!.Value.Value);

        // The operator knows about a link that the source does not show, or its other side is not in the run.
        Assert.Contains("shows no use", Build([Link("one", "web")], Source("web"), one).Single(static edge => edge.Consumer is not null).Note);
        Assert.Contains("provider is not in this run", Assert.Single(Build([Link("one", "web")], Source("web"))).Note);

        static (EdgeStrength, bool) Describe(GraphEdge edge) => (edge.Strength, edge.IsCurrent);
    }

    [Fact]
    public void Should_Read_Controllers_And_Documents_When_They_Describe_Routes()
    {
        var facts = Facts(
            ("OrdersController.cs", """
                [ApiController]
                [Route("api/[controller]")]
                public class OrdersController : ControllerBase
                {
                    [HttpGet("{id}")]
                    public int Get(int id) => id;
                    [HttpPost]
                    public void Add() { }
                }
                """),
            ("openapi/v1.json", """{ "openapi": "3.1.0", "paths": { "/api/stock": { "summary": "x", "delete": {} } } }"""),
            ("client.ts", """
                await fetch('/api/orders', { method: 'POST', body });
                await apiClient.delete<void>("/api/stock");
                """));

        Assert.Equal([("GET", "/api/orders/{}"), ("POST", "/api/orders"), ("DELETE", "/api/stock")], facts.Routes.Select(static item => (item.Method, item.Route)));
        Assert.Equal([("POST", "/api/orders", 1), ("DELETE", "/api/stock", 2)], facts.Calls.Select(static item => (item.Method, item.Route, item.Line)));
    }

    [Fact]
    public void Should_Name_The_File_When_It_Cannot_Be_Read()
    {
        var facts = Facts(
            ("a.csproj", "<Project>"), ("package.json", "{"), ("b.csproj", """<!DOCTYPE x [<!ENTITY e SYSTEM "file:///etc/passwd">]><Project>&e;</Project>"""));

        Assert.Equal(["a.csproj", "package.json", "b.csproj"], facts.Unreadable);
        Assert.Empty(facts.Offered());
    }

    [Fact]
    public void Should_Find_Importers_When_They_Use_An_Alias_Or_An_Index()
    {
        var facts = Facts(
            ("src/api/index.ts", "export const a = 1;"), ("src/one.ts", "import { a } from './api';"), ("src/two.tsx", "import { a } from \"@/api\";"),
            ("src/three.ts", "import { a } from './other/api';"), ("src/four.ts", "const x = await import('../src/api/index.js');"), ("src/five.ts", "import '@shop/ui/style';"));

        Assert.Equal(["src/four.ts", "src/one.ts", "src/two.tsx"], facts.ImportersOf("src/api/index.ts").Order(StringComparer.Ordinal));
        Assert.Equal(["src/five.ts"], facts.ImportersOf("@shop/ui"));
    }

    [Fact]
    public void Should_Stop_And_Name_The_Cycle_When_Repositories_Depend_On_Each_Other()
    {
        GraphEdge[] edges = [Edge("a", "b"), Edge("b", "c"), Edge("c", "a"), Edge("d", "a"), Edge("e", "d"), Edge("f", "a", VersionState.ConsumerOlder), Edge("x", null)];

        Assert.Equal(["a", "b", "c"], Assert.Single(GraphWalk.Cycles(edges)).Select(static id => id.Value));
        Assert.Equal([("c", 1), ("d", 1), ("b", 2), ("e", 2)], Impact(5));
        Assert.Equal([("c", 1), ("d", 1)], Impact(1));

        IEnumerable<(string, int)> Impact(int depth) => GraphWalk.Impact(edges, [RepositoryId.Parse("a")], depth)
            .OrderBy(static item => item.Value).ThenBy(static item => item.Key.Value, StringComparer.Ordinal).Select(static item => (item.Key.Value, item.Value));
    }

    private static IReadOnlyList<GraphEdge> Build(params GraphSource[] sources) => Build([], sources);

    private static IReadOnlyList<GraphEdge> Build(IReadOnlyList<RelationshipSettings> links, params GraphSource[] sources) => GraphBuilder.Build(
        Guid.Empty,
        new WorkspaceSettings
        {
            Id = WorkspaceId.Parse("shop"),
            Provider = "fake",
            Limits = new LimitSettings(),
            Repositories = [],
            Groups = [],
            Relationships = links,
            Schedules = [],
        },
        sources);

    private static RelationshipSettings Link(string provider, string consumer) =>
        new() { Provider = RepositoryId.Parse(provider), Consumer = RepositoryId.Parse(consumer), Type = ContractType.Http, Contract = "items" };

    private static GraphSource Source(string repository, params (string Path, string Text)[] files) =>
        new(new RunSnapshot { RunId = Guid.Empty, Repository = RepositoryId.Parse(repository), Ref = "main", Commit = Sha(repository), Tree = Sha(repository) }, Facts(files));

    private static ContractFacts Facts(params (string Path, string Text)[] files)
    {
        var facts = new ContractFacts();
        foreach (var (path, text) in files)
        {
            facts.Read(new SourceEntry(path, SourceEntryKind.File, "id", text.Length), text);
        }

        return facts;
    }

    private static CommitSha Sha(string repository) => CommitSha.Parse(Convert.ToHexStringLower(System.Text.Encoding.ASCII.GetBytes(repository)).PadRight(40, '0'));

    private static GraphEdge Edge(string consumer, string? provider, VersionState version = VersionState.Same) => new()
    {
        RunId = Guid.Empty,
        Key = $"{consumer}>{provider}",
        Consumer = RepositoryId.Parse(consumer),
        Provider = provider is null ? null : RepositoryId.Parse(provider),
        Type = ContractType.Nuget,
        Contract = "x",
        Origin = EdgeOrigin.Static,
        Strength = EdgeStrength.Strong,
        Version = version,
    };
}
