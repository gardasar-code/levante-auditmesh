using System.Net;
using System.Text.Json;
using Levante.AuditMesh.Executor;

namespace Levante.AuditMesh.Tests.Unit.Execution;

public sealed class ModelQuestionTests : IDisposable
{
    private static readonly Uri Url = new("http://provider.example/v1/chat/completions");

    private readonly DirectoryInfo _input = Directory.CreateTempSubdirectory("auditmesh-");

    public ModelQuestionTests()
    {
        foreach (var (name, text) in (ReadOnlySpan<(string, string)>)[("model.txt", "coder\n"), ("instructions.md", "Rules"), ("question.json", """{"q":"\u0022"}"""), ("schema.json", """{"type":"object"}""")])
        {
            File.WriteAllText(Path.Combine(_input.FullName, name), text);
        }
    }

    public void Dispose() => _input.Delete(recursive: true);

    [Fact]
    public async Task Should_Send_Rules_And_Data_Apart_And_No_Tools_When_It_Asks()
    {
        JsonElement sent = default;

        var (exit, lines) = await AskAsync(async request =>
        {
            sent = JsonElement.Parse(await request.Content!.ReadAsStringAsync(TestContext.Current.CancellationToken));
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"id":"x"}""") };
        });

        Assert.Equal(0, exit);
        Assert.Equal(["model", "messages", "response_format", "stream", "max_tokens"], sent.EnumerateObject().Select(static item => item.Name));
        Assert.Equal(16_000, sent.GetProperty("max_tokens").GetInt32());
        Assert.Equal("coder", sent.GetProperty("model").GetString());
        Assert.Equal(
            [("system", "Rules"), ("user", """{"q":"\u0022"}""")], sent.GetProperty("messages").EnumerateArray().Select(static item => (item.GetProperty("role").GetString(), item.GetProperty("content").GetString())));
        Assert.Equal("""{"type":"json_schema","json_schema":{"name":"answer","strict":true,"schema":{"type":"object"}}}""", sent.GetProperty("response_format").GetRawText());
        Assert.Equal("started", lines[0].GetProperty("type").GetString());
        Assert.Equal("""{"type":"response","status":200,"retryAfter":null,"body":{"id":"x"}}""", lines[1].GetRawText());
    }

    [Fact]
    public async Task Should_Pass_On_The_Status_When_The_Answer_Is_Not_Json()
    {
        var (exit, lines) = await AskAsync(static _ => Task.FromResult(
            new HttpResponseMessage(HttpStatusCode.TooManyRequests) { Headers = { RetryAfter = new(TimeSpan.FromSeconds(30)) }, Content = new StringContent("<html>") }));

        Assert.Equal(0, exit);
        Assert.Equal("""{"type":"response","status":429,"retryAfter":30,"body":null}""", lines[1].GetRawText());
    }

    [Fact]
    public async Task Should_Fail_Without_An_Answer_When_The_Server_Is_Not_There()
    {
        var (exit, lines) = await AskAsync(static _ => throw new HttpRequestException("Refused."));

        Assert.Equal(1, exit);
        Assert.Single(lines);
    }

    [Fact]
    public async Task Should_Limit_The_Answer_As_Configured_When_The_Server_Uses_Another_Name()
    {
        JsonElement sent = default;

        await AskAsync(
            async request =>
            {
                sent = JsonElement.Parse(await request.Content!.ReadAsStringAsync(TestContext.Current.CancellationToken));
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{}") };
            },
            "4000",
            "max_completion_tokens");

        Assert.Equal(4000, sent.GetProperty("max_completion_tokens").GetInt32());
        Assert.False(sent.TryGetProperty("max_tokens", out _));
    }

    private async Task<(int Exit, List<JsonElement> Lines)> AskAsync(
        Func<HttpRequestMessage, Task<HttpResponseMessage>> answer, string? tokens = null, string? field = null)
    {
        using var http = new HttpClient(new Handler(answer));
        await using var output = new StringWriter();
        var exit = await ModelQuestion.RunAsync(http, Url, _input.FullName, output, tokens, field);
        return (exit, [.. output.ToString().Split(output.NewLine, StringSplitOptions.RemoveEmptyEntries).Select(static line => JsonElement.Parse(line))]);
    }

    private sealed class Handler(Func<HttpRequestMessage, Task<HttpResponseMessage>> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => answer(request);
    }
}
