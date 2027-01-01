using System.Buffers.Binary;
using System.Text;
using Levante.AuditMesh.Executor;

namespace Levante.AuditMesh.Tests.Unit.Execution;

public sealed class ExecutorTests
{
    private static readonly string Image = $"runner@sha256:{new string('a', 64)}";

    private static readonly Recipe Valid = new() { Image = Image, Command = ["run"] };

    private static readonly ProviderAccess Provider = new() { Url = new Uri("https://provider.example"), Paths = ["/v1/messages"], CredentialFile = "/secrets/provider" };

    [Fact]
    public void Should_Accept_The_Settings_When_Everything_Is_Fixed() =>
        Assert.Empty(Options(Valid with { Provider = Provider }).Validate());

    public static TheoryData<string> Mistakes => [.. Wrong.Keys];

    private static Dictionary<string, Recipe> Wrong => new()
    {
        ["a tag"] = Valid with { Image = "runner:latest" },
        ["no command"] = Valid with { Command = [] },
        ["no limit of memory"] = Valid with { MemoryMb = 0 },
        ["no limit of processes"] = Valid with { Processes = -1 },
        ["no limit of time"] = Valid with { TimeoutSeconds = 0 },
        ["plain http"] = Valid with { Provider = Provider with { Url = new Uri("http://provider.example") } },
        ["a path in the address"] = Valid with { Provider = Provider with { Url = new Uri("https://provider.example/v1") } },
        ["an account in the address"] = Valid with { Provider = Provider with { Url = new Uri("https://user@provider.example") } },
        ["every path"] = Valid with { Provider = Provider with { Paths = [] } },
        ["no credential"] = Valid with { Provider = Provider with { CredentialFile = "" } },
        ["an api and a program"] = Valid with { Api = ModelApi.ChatCompletions, Provider = Provider },
        ["an api with a variable it does not know"] = Valid with { Api = ModelApi.ChatCompletions, Command = [], Provider = Provider, Environment = new() { ["OTHER"] = "1" } },
        ["an api without a limit of the answer"] = Valid with { Api = ModelApi.ChatCompletions, Command = [], Provider = Provider, Environment = new() { ["ANSWER_TOKENS"] = "0" } },
        ["an api with an invented field"] = Valid with { Api = ModelApi.ChatCompletions, Command = [], Provider = Provider, Environment = new() { ["ANSWER_TOKENS_FIELD"] = "tools" } },
        ["an api without a provider"] = Valid with { Api = ModelApi.ChatCompletions, Command = [] },
        ["an api with two paths"] = Valid with { Api = ModelApi.ChatCompletions, Command = [], Provider = Provider with { Paths = ["/a", "/b"] } },
    };

    [Theory]
    [MemberData(nameof(Mistakes))]
    public void Should_Name_The_Recipe_When_It_Is_Open(string mistake) =>
        Assert.StartsWith("Recipes:test: ", Assert.Single(Options(Wrong[mistake]).Validate()), StringComparison.Ordinal);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Should_Need_A_Single_Call_When_The_Program_Repeats_By_Itself(bool singleCall)
    {
        var recipe = Valid with { Provider = Provider with { SingleCall = singleCall } };
        var options = Options(recipe) with { Recipes = new() { ["opencode"] = recipe } };

        Assert.Equal(singleCall ? [] : ["Recipes:opencode: OpenCode repeats failed calls by itself: Provider:SingleCall=true is required."], options.Validate());
    }

    [Fact]
    public void Should_Ask_With_Its_Own_Image_When_The_Recipe_Names_An_Api()
    {
        var options = Options(new Recipe { Api = ModelApi.ChatCompletions, Provider = Provider, Environment = new() { ["ANSWER_TOKENS"] = "4000", ["ANSWER_TOKENS_FIELD"] = "max_completion_tokens" } }).Complete();

        Assert.Empty(options.Validate());
        Assert.Equal(Image, options.Recipes["test"].Image);
    }

    [Fact]
    public async Task Should_Separate_The_Streams_When_Lines_Come_In_Parts()
    {
        using var output = Output((1, "fir"), (2, "bad\n"), (1, "st\nsecond\n\nla"), (1, "st"));

        var lines = await ReadAsync(output, 1024);

        Assert.Equal([(true, "bad"), (false, "first"), (false, "second"), (false, ""), (false, "last")], lines);
    }

    [Fact]
    public async Task Should_Stop_Reading_When_A_Line_Never_Ends()
    {
        using var output = Output((1, new string('x', 600)), (2, new string('y', 600)));

        await Assert.ThrowsAsync<OutputLimitException>(() => ReadAsync(output, 1024));
    }

    private static ExecutorOptions Options(Recipe recipe) => new()
    {
        TokenSha256 = new string('0', 64),
        Image = Image,
        Recipes = new() { ["test"] = recipe },
    };

    private static ContainerOutput Output(params (byte Stream, string Text)[] frames)
    {
        var stream = new MemoryStream();
        foreach (var (kind, text) in frames)
        {
            var header = new byte[8];
            header[0] = kind;
            BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), text.Length);
            stream.Write(header);
            stream.Write(Encoding.UTF8.GetBytes(text));
        }

        stream.Position = 0;
        return new ContainerOutput(stream, stream);
    }

    private static async Task<List<(bool, string)>> ReadAsync(ContainerOutput output, long limit)
    {
        var lines = new List<(bool, string)>();
        await foreach (var line in output.ReadLinesAsync(limit, TestContext.Current.CancellationToken))
        {
            lines.Add(line);
        }

        return lines;
    }
}
