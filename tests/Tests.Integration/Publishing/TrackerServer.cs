using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json.Nodes;
using Levante.AuditMesh.Application.Settings;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace Levante.AuditMesh.Tests.Integration.Publishing;

/// <summary>Answers like GitHub or GitLab, as far as the publishers need it. It stands in for a real server and belongs to one test.</summary>
internal sealed class TrackerServer(PublishKind kind) : IAsyncDisposable
{
    public const string Token = "synthetic-token";
    private const long Bot = 7;

    private readonly WebApplication _app = WebApplication.CreateSlimBuilder().Build();
    private readonly Lock _gate = new();

    public List<Issue> Issues { get; } = [];

    /// <summary>Method, path and body.</summary>
    public ConcurrentQueue<(string Method, string Path, string Body)> Requests { get; } = [];

    public bool IsPublic { get; set; }

    public bool HasIssues { get; set; } = true;

    public bool CanSetLabels { get; set; } = true;

    /// <summary>Answers instead of the server. The request may have been carried out before.</summary>
    public Func<HttpRequest, IResult?>? Before { get; set; }

    public Func<HttpRequest, IResult?>? After { get; set; }

    public string Address => _app.Urls.First();

    private bool IsGitHub => kind == PublishKind.GitHub;

    public string Project => IsGitHub ? "example/orders" : "example/team/orders";

    public async Task StartAsync(CancellationToken ct)
    {
        _app.Urls.Add("http://127.0.0.1:0");
        _app.Map("/api/{**path}", (Delegate)AnswerAsync);
        await _app.StartAsync(ct);
    }

    public ValueTask DisposeAsync() => _app.DisposeAsync();

    public Issue Add(long author, string text, bool pullRequest = false)
    {
        lock (_gate)
        {
            var issue = new Issue { Number = Issues.Count + 1, Author = author, Title = "Other", Text = text, IsPullRequest = pullRequest };
            Issues.Add(issue);
            return issue;
        }
    }

    private async Task<IResult> AnswerAsync(HttpContext context)
    {
        var request = context.Request;
        using var reader = new StreamReader(request.Body);
        var body = await reader.ReadToEndAsync(context.RequestAborted);
        // The escaped name of a project of GitLab must stay one part of the path.
        var path = context.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpRequestFeature>()!.RawTarget.Split('?')[0]["/api/".Length..];
        Requests.Enqueue((request.Method, path, body));
        var token = IsGitHub ? request.Headers.Authorization.ToString() : request.Headers["PRIVATE-TOKEN"].ToString();
        if (token != (IsGitHub ? $"Bearer {Token}" : Token) || request.Headers.UserAgent.Count == 0)
        {
            return Results.Text("canary-answer", statusCode: 401);
        }

        if (Before?.Invoke(request) is { } early)
        {
            return early;
        }

        IResult result;
        lock (_gate)
        {
            result = Answer(request, path, body.Length == 0 ? [] : JsonNode.Parse(body)!.AsObject());
        }

        return After?.Invoke(request) ?? result;
    }

    private IResult Answer(HttpRequest request, string path, JsonObject body)
    {
        var project = IsGitHub ? $"repos/{Project}" : $"projects/{Uri.EscapeDataString(Project)}";
        if (path == "user")
        {
            return Results.Json(IsGitHub ? new JsonObject { ["id"] = Bot, ["login"] = "audit-bot" } : new JsonObject { ["id"] = Bot, ["username"] = "audit-bot" });
        }

        if (path == project)
        {
            return Results.Json(IsGitHub
                ? new JsonObject { ["private"] = !IsPublic, ["has_issues"] = HasIssues }
                : new JsonObject { ["visibility"] = IsPublic ? "public" : "private", ["issues_access_level"] = HasIssues ? "enabled" : "disabled" });
        }

        if (path == $"{project}/issues")
        {
            return request.Method == "POST" ? Results.Json(Show(Write(new Issue { Number = Issues.Count + 1, Author = Bot }, body)), statusCode: 201) : List(request);
        }

        var parts = path.StartsWith($"{project}/issues/", StringComparison.Ordinal) ? path[$"{project}/issues/".Length..].Split('/') : [];
        if (parts.Length == 0 || Issues.FirstOrDefault(item => $"{item.Number}" == parts[0]) is not { } issue)
        {
            return Results.NotFound("canary-answer");
        }

        if (parts.Length == 2)
        {
            Label(issue, body["labels"]!.AsArray().Select(static item => (string)item!));
            return Results.Json(Show(issue)["labels"]!.DeepClone());
        }

        return Results.Json(Show(request.Method == "GET" ? issue : Write(issue, body)));
    }

    private IResult List(HttpRequest request)
    {
        var (page, size) = (Number("page"), Number("per_page"));
        Assert.Equal("all", request.Query["state"]);
        Assert.Equal(IsGitHub ? "audit-bot" : $"{Bot}", request.Query[IsGitHub ? "creator" : "author_id"]);
        return Results.Json(new JsonArray([.. Issues.AsEnumerable().Reverse().Skip((page - 1) * size).Take(size).Select(Show)]));

        int Number(string name) => int.Parse(request.Query[name]!, CultureInfo.InvariantCulture);
    }

    private Issue Write(Issue issue, JsonObject body)
    {
        issue.Title = (string)body["title"]!;
        issue.Text = (string)body[IsGitHub ? "body" : "description"]!;
        issue.Closed = IsGitHub ? (string?)body["state"] == "closed" : (string?)body["state_event"] switch { "close" => true, "reopen" => false, _ => issue.Closed };
        Label(issue, IsGitHub
            ? body["labels"]?.AsArray().Select(static item => (string)item!) ?? []
            : ((string?)(body["labels"] ?? body["add_labels"]))?.Split(',') ?? []);
        if (!Issues.Contains(issue))
        {
            Issues.Add(issue);
        }

        return issue;
    }

    private void Label(Issue issue, IEnumerable<string> labels)
    {
        if (CanSetLabels)
        {
            issue.Labels.UnionWith(labels);
        }
    }

    private JsonObject Show(Issue issue)
    {
        var url = $"https://tracker.example/{Project}/issues/{issue.Number}";
        if (!IsGitHub)
        {
            return new JsonObject
            {
                ["iid"] = issue.Number,
                ["web_url"] = url,
                ["state"] = issue.Closed ? "closed" : "opened",
                ["description"] = issue.Text,
                ["author"] = new JsonObject { ["id"] = issue.Author, ["username"] = "x" },
                ["labels"] = new JsonArray([.. issue.Labels.Select(static item => (JsonNode)item)]),
            };
        }

        var result = new JsonObject
        {
            ["number"] = issue.Number,
            ["html_url"] = url,
            ["state"] = issue.Closed ? "closed" : "open",
            ["body"] = issue.Text,
            ["user"] = new JsonObject { ["id"] = issue.Author, ["login"] = "x" },
            ["labels"] = new JsonArray([.. issue.Labels.Select(static item => new JsonObject { ["name"] = item })]),
        };
        if (issue.IsPullRequest)
        {
            result["pull_request"] = new JsonObject();
        }

        return result;
    }

    public sealed class Issue
    {
        public required int Number { get; init; }

        public required long Author { get; init; }

        public string Title { get; set; } = string.Empty;

        public string Text { get; set; } = string.Empty;

        public bool Closed { get; set; }

        public bool IsPullRequest { get; init; }

        public SortedSet<string> Labels { get; } = new(StringComparer.Ordinal);
    }
}
