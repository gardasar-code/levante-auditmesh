using System.Formats.Tar;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Levante.AuditMesh.Executor;
using Levante.AuditMesh.Sandbox;
using Microsoft.Extensions.Time.Testing;

namespace Levante.AuditMesh.Tests.Unit.Execution;

public sealed class UpdateTests : IDisposable
{
    private const string Package = "@openai/codex";
    private const string Version = "0.180.0-linux-arm64";

    /// <summary>What the registry of npm really says about this version.</summary>
    private const string Description = """
        {"name":"@openai/codex","version":"0.180.0-linux-arm64","dist":{
        "integrity":"sha512-8biBqj5XLrjfB1PKB5/WlZjKUGhQ8koRBVi5CIRwg97ZXlcd039vizJ3gOfr/3z/0sUaI+9Rx8GVEtS+fsQ5sA==",
        "signatures":[{"keyid":"SHA256:DhQ8wR5APBvFHLF/+Tc+AYvPOdTpcIDqOhxsBHRwC7U",
        "sig":"MEUCIBkJ4KQNPIZZfMZFO6u+AJEHgF2c2cpMMl4SvuHGSFOpAiEAhVRRovccPqqpsFeDo0eSeyWKr5zZvpkS43GvUxWWu+s="}]}}
        """;

    private static readonly string Image = $"sha256:{new string('a', 64)}";

    private readonly string _directory = Directory.CreateTempSubdirectory("auditmesh-").FullName;
    private readonly FakeTimeProvider _time = new();

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Fact]
    public void Should_Accept_The_Package_When_Npm_Signed_It() =>
        Assert.StartsWith("sha512-8biB", PackageRegistry.Verify(JsonElement.Parse(Description), Package, Version, [RegistryOptions.Npm]), StringComparison.Ordinal);

    [Theory]
    [InlineData("sha512-8biB", "sha512-9biB")]
    [InlineData("sha512-", "sha1-")]
    [InlineData("\"name\":\"@openai/codex\"", "\"name\":\"@openai/codec\"")]
    [InlineData("\"version\":\"0.180.0-linux-arm64\"", "\"version\":\"0.179.0-linux-arm64\"")]
    [InlineData("SHA256:DhQ8", "SHA256:XhQ8")]
    [InlineData("\"sig\":\"MEUC", "\"sig\":\"MEUD")]
    [InlineData("\"sig\":\"MEUC", "\"sig\":\"?")]
    [InlineData("\"signatures\":[", "\"other\":[")]
    [InlineData("\"dist\":{", "\"dust\":{")]
    public void Should_Refuse_The_Package_When_Its_Description_Was_Changed(string from, string to) =>
        Assert.Throws<UpdateException>(() => PackageRegistry.Verify(JsonElement.Parse(Description.Replace(from, to, StringComparison.Ordinal)), Package, Version, [RegistryOptions.Npm]));

    [Fact]
    public async Task Should_Take_Only_The_Program_When_The_Package_Has_More()
    {
        var program = "package/vendor/x86_64-unknown-linux-musl/bin/codex";
        await ExtractAsync(File(program, "program"), File("package/vendor/x86_64-unknown-linux-musl/bin/codex-other", "other"), File("../../etc/passwd", "bad"));

        await using var reader = new TarReader(System.IO.File.OpenRead(Path.Combine(_directory, "archive")));
        var entry = (await reader.GetNextEntryAsync(copyData: true, TestContext.Current.CancellationToken))!;
        Assert.Equal(("codex", "program", (UnixFileMode)0b101_101_101), (entry.Name, await new StreamReader(entry.DataStream!).ReadToEndAsync(TestContext.Current.CancellationToken), entry.Mode));
        Assert.Null(await reader.GetNextEntryAsync(copyData: false, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Should_Refuse_The_Package_When_The_Program_Is_Not_One_File()
    {
        var program = "package/vendor/x86_64-unknown-linux-musl/bin/codex";

        await Assert.ThrowsAsync<UpdateException>(() => ExtractAsync(File("package/README.md", "x")));
        await Assert.ThrowsAsync<UpdateException>(() => ExtractAsync(File(program, "a"), File(program, "b")));
        await Assert.ThrowsAsync<UpdateException>(() => ExtractAsync(new PaxTarEntry(TarEntryType.SymbolicLink, program) { LinkName = "/bin/sh" }));
        await System.IO.File.WriteAllTextAsync(Path.Combine(_directory, "package"), "not an archive", TestContext.Current.CancellationToken);
        await Assert.ThrowsAsync<UpdateException>(() => PackageRegistry.ExtractAsync(
            Path.Combine(_directory, "package"), AgentProgram.All["codex"].IsProgram, "codex", Path.Combine(_directory, "archive"), TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("codex", "0.180.0", true)]
    [InlineData("codex", "0.200.1", true)]
    [InlineData("codex", "0.179.9", false)]
    [InlineData("codex", "1.0.0", false)]
    [InlineData("claude", "2.1.357", false)]
    [InlineData("claude", "2.2.0", true)]
    [InlineData("claude", "3.0.0", false)]
    [InlineData("opencode", "1.19.5", false)]
    [InlineData("opencode", "1.20.0", true)]
    [InlineData("opencode", "2.0.0", false)]
    public void Should_Know_Which_Versions_The_Adapter_Understands(string program, string version, bool supported) =>
        Assert.Equal(supported, AgentProgram.All[program].Supports(AgentProgram.ParseVersion(version)!));

    [Theory]
    [InlineData("0.181.0-alpha.1")]
    [InlineData("latest")]
    [InlineData("0.181")]
    [InlineData("0.181.0/../../x")]
    [InlineData("99999999999.0.0")]
    [InlineData(null)]
    public void Should_Not_Read_A_Version_When_It_Is_Not_Three_Numbers(string? text) => Assert.Null(AgentProgram.ParseVersion(text));

    [Fact]
    public void Should_Keep_The_Image_Of_A_Series_When_Another_One_Is_Activated()
    {
        var series = Guid.NewGuid();
        var store = Store();
        Assert.Equal(Image, store.Choose("codex", series));

        store.Change("codex", static state => state with { Active = state.Active with { Image = "sha256:new" }, Previous = state.Active });

        Assert.Equal((Image, "sha256:new", "sha256:new"), (store.Choose("codex", series), store.Choose("codex", Guid.NewGuid()), store.Choose("codex", null)));
        // Also after a restart.
        Assert.Equal(Image, Store().Choose("codex", series));
        _time.Advance(TimeSpan.FromDays(15));
        store.Choose("codex", Guid.NewGuid());
        Assert.Single(store.Find("codex")!.Series);
    }

    [Fact]
    public void Should_Begin_Again_When_The_Settings_Name_Another_Image()
    {
        Store().Change("codex", static state => state with { Active = state.Active with { Image = "sha256:new", Version = "0.181.0" } });
        var other = $"sha256:{new string('b', 64)}";

        Assert.Equal(new InstalledRuntime(other, null, null, _time.GetUtcNow()), Store(other).Find("codex")!.Active);
    }

    [Fact]
    public void Should_Keep_The_Old_State_When_The_Executor_Stopped_While_Writing()
    {
        Store().Change("codex", static state => state with { Active = state.Active with { Version = "0.180.0" } });
        System.IO.File.WriteAllText(Path.Combine(_directory, "runtimes.json.next"), "{\"codex\":");

        Assert.Equal("0.180.0", Store().Find("codex")!.Active.Version);
    }

    public static TheoryData<string> Mistakes => [.. Wrong.Keys];

    private static Dictionary<string, UpdateOptions> Wrong => new()
    {
        ["another program"] = new() { Program = "npm" },
        ["an unsupported version"] = new() { Program = "codex", Version = "0.100.0" },
        ["a version for another policy"] = new() { Program = "codex", Policy = UpdatePolicy.OnStart, Version = "0.180.0" },
        ["no pause"] = new() { Program = "codex", Policy = UpdatePolicy.Scheduled, Hours = 0 },
    };

    [Theory]
    [MemberData(nameof(Mistakes))]
    public void Should_Not_Start_When_The_Updates_Are_Not_Clear(string mistake) => Assert.StartsWith("Recipes:codex: Updates: ", Assert.Single(Options(Image, Wrong[mistake]).Validate()), StringComparison.Ordinal);

    [Fact]
    public void Should_Not_Start_When_A_Key_Or_The_Directory_Is_Missing()
    {
        var options = Options(Image, new UpdateOptions { Program = "codex" });

        Assert.Empty(options.Validate());
        Assert.StartsWith("StateDirectory", Assert.Single((options with { StateDirectory = "state" }).Validate()), StringComparison.Ordinal);
        Assert.StartsWith("Registry: Keys", Assert.Single((options with { Registry = new RegistryOptions { Keys = [new RegistryKey { Id = "x", Key = "AAAA" }] } }).Validate()), StringComparison.Ordinal);
        Assert.StartsWith("Registry: Url", Assert.Single((options with { Registry = new RegistryOptions { Url = new Uri("http://registry.example") } }).Validate()), StringComparison.Ordinal);
    }

    private static PaxTarEntry File(string name, string text) => new(TarEntryType.RegularFile, name) { DataStream = new MemoryStream(Encoding.UTF8.GetBytes(text)) };

    private async Task ExtractAsync(params TarEntry[] entries)
    {
        var package = Path.Combine(_directory, "package");
        await using (var writer = new TarWriter(new GZipStream(System.IO.File.Create(package), CompressionLevel.Fastest)))
        {
            foreach (var entry in entries)
            {
                await writer.WriteEntryAsync(entry, TestContext.Current.CancellationToken);
            }
        }

        await PackageRegistry.ExtractAsync(package, AgentProgram.All["codex"].IsProgram, "codex", Path.Combine(_directory, "archive"), TestContext.Current.CancellationToken);
    }

    private RuntimeStore Store(string? image = null) => new(Options(image ?? Image, new UpdateOptions { Program = "codex" }), _time);

    private ExecutorOptions Options(string image, UpdateOptions updates) => new()
    {
        TokenSha256 = new string('0', 64),
        Image = Image,
        StateDirectory = _directory,
        Recipes = new()
        {
            ["codex"] = new Recipe
            {
                Image = image,
                Command = ["run-agent"],
                Updates = updates,
                Provider = new ProviderAccess { Url = new Uri("https://provider.example"), Paths = ["/v1/responses"], CredentialFile = "/x" },
            },
        },
    };
}
