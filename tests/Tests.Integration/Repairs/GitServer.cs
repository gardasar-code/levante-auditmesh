using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using Levante.AuditMesh.Application.Repairs;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Tests.Fixtures;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace Levante.AuditMesh.Tests.Integration.Repairs;

/// <summary>Answers like GitHub or GitLab for branches, contents and requests. It stands in for a real server and belongs to one test.</summary>
internal sealed class GitServer(PublishKind kind) : IAsyncDisposable
{
    public const string Token = "synthetic-token";

    private readonly WebApplication _app = WebApplication.CreateSlimBuilder().Build();
    private readonly Lock _gate = new();
    private readonly Dictionary<string, byte[]> _blobs = [];
    private readonly Dictionary<string, Dictionary<string, Entry>> _trees = [];
    private int _next;

    public Dictionary<string, Commit> Commits { get; } = [];

    public Dictionary<string, string> Branches { get; } = [];

    public List<Request> Requests { get; } = [];

    /// <summary>Method and path of everything that is not only read.</summary>
    public ConcurrentQueue<string> Writes { get; } = [];

    public bool IsPublic { get; set; }

    public bool HasDrafts { get; set; } = true;

    public Func<HttpRequest, IResult?>? Before { get; set; }

    /// <summary>Answers instead of the server after it has done what was asked.</summary>
    public Func<HttpRequest, IResult?>? After { get; set; }

    private bool IsGitHub => kind == PublishKind.GitHub;

    public string Project => IsGitHub ? "example/orders" : "example/team/orders";

    public RepairPublishSettings Settings => new() { Kind = kind, ApiUrl = $"{_app.Urls.First()}/api", Project = Project, CredentialsRef = SecretRef.Parse("secret:git") };

    public string Host => new Uri(_app.Urls.First()).Authority;

    public Task StartAsync(CancellationToken ct)
    {
        _app.Urls.Add("http://127.0.0.1:0");
        _app.Map("/api/{**path}", (Delegate)AnswerAsync);
        return _app.StartAsync(ct);
    }

    /// <summary>Takes the branch of a repository on the disk.</summary>
    public async Task LoadAsync(string repository, CancellationToken ct)
    {
        var commit = (await SyntheticRepository.GitAsync(repository, ct, "rev-parse", "HEAD")).Trim();
        Dictionary<string, Entry> tree = new(StringComparer.Ordinal);
        foreach (var line in (await SyntheticRepository.GitAsync(repository, ct, "ls-tree", "-r", "HEAD")).Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var (head, path) = (line.Split('\t')[0].Split(' '), line.Split('\t')[1]);
            tree[path] = new Entry(head[0], head[2]);
            _blobs[head[2]] = await File.ReadAllBytesAsync(Path.Combine(repository, path), ct);
        }

        Commits[commit] = new Commit([], AddTree(tree), "start");
        Branches[SyntheticRepository.Branch] = commit;
    }

    public ValueTask DisposeAsync() => _app.DisposeAsync();

    public string Read(string branch, string path) => System.Text.Encoding.UTF8.GetString(_blobs[_trees[Commits[Branches[branch]].Tree][path].Id]);

    /// <summary>Somebody pushes a commit.</summary>
    public void Push(string branch, string path, string text)
    {
        var bytes = System.Text.Encoding.UTF8.GetBytes(text);
        var parent = Branches[branch];
        Branches[branch] = AddCommit([parent], new(_trees[Commits[parent].Tree]) { [path] = new Entry("100644", AddBlob(bytes)) }, "other");
    }

    private async Task<IResult> AnswerAsync(HttpContext context)
    {
        var request = context.Request;
        using var reader = new StreamReader(request.Body);
        var body = await reader.ReadToEndAsync(context.RequestAborted);
        var path = context.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpRequestFeature>()!.RawTarget.Split('?')[0]["/api/".Length..];
        if ((IsGitHub ? request.Headers.Authorization.ToString() : request.Headers["PRIVATE-TOKEN"].ToString()) != (IsGitHub ? $"Bearer {Token}" : Token))
        {
            return Results.Text("canary-answer", statusCode: 401);
        }

        if (request.Method != "GET")
        {
            Writes.Enqueue($"{request.Method} {path}");
        }

        if (Before?.Invoke(request) is { } early)
        {
            return early;
        }

        IResult result;
        lock (_gate)
        {
            var project = IsGitHub ? $"repos/{Project}" : $"projects/{Uri.EscapeDataString(Project)}";
            var json = body.Length == 0 ? [] : JsonNode.Parse(body)!.AsObject();
            result = path == project ? Results.Json(IsGitHub ? new JsonObject { ["private"] = !IsPublic } : new JsonObject { ["visibility"] = IsPublic ? "public" : "private" })
                : !path.StartsWith($"{project}/", StringComparison.Ordinal) ? Results.NotFound("canary-answer")
                : IsGitHub ? GitHub(request, path[(project.Length + 1)..], json) : GitLab(request, path[(project.Length + 1)..], json);
        }

        return After?.Invoke(request) ?? result;
    }

    private IResult GitHub(HttpRequest request, string path, JsonObject body)
    {
        switch (request.Method, path)
        {
            case ("GET", _) when path.StartsWith("git/ref/heads/", StringComparison.Ordinal):
                return Branches.TryGetValue(path["git/ref/heads/".Length..], out var head) ? Results.Json(Reference(head)) : Results.NotFound();
            case ("GET", _) when path.StartsWith("git/commits/", StringComparison.Ordinal):
                return Results.Json(Show(path["git/commits/".Length..]));
            case ("GET", _) when path.StartsWith("git/trees/", StringComparison.Ordinal):
                return Results.Json(new JsonObject
                {
                    ["truncated"] = false,
                    ["tree"] = new JsonArray(
                    [
                        new JsonObject { ["path"] = "src", ["mode"] = "040000", ["type"] = "tree", ["sha"] = "x" },
                        .. _trees[path["git/trees/".Length..]].Select(static item => new JsonObject { ["path"] = item.Key, ["mode"] = item.Value.Mode, ["type"] = "blob", ["sha"] = item.Value.Id }),
                    ]),
                });
            case ("POST", "git/blobs"):
                Assert.Equal("base64", (string?)body["encoding"]);
                return Results.Json(new JsonObject { ["sha"] = AddBlob(Convert.FromBase64String((string)body["content"]!)) }, statusCode: 201);
            case ("POST", "git/trees"):
                Dictionary<string, Entry> tree = new(_trees[(string)body["base_tree"]!]);
                foreach (var item in body["tree"]!.AsArray())
                {
                    tree[(string)item!["path"]!] = new Entry((string)item["mode"]!, (string)item["sha"]!);
                }

                return Results.Json(new JsonObject { ["sha"] = AddTree(tree) }, statusCode: 201);
            case ("POST", "git/commits"):
                return Results.Json(
                    Show(AddCommit([.. body["parents"]!.AsArray().Select(static item => (string)item!)], _trees[(string)body["tree"]!], (string)body["message"]!)), statusCode: 201);
            case ("POST", "git/refs"):
                var name = ((string)body["ref"]!)["refs/heads/".Length..];
                return Branches.TryAdd(name, (string)body["sha"]!) ? Results.Json(Reference(Branches[name]), statusCode: 201) : Results.UnprocessableEntity();
            case ("DELETE", _) when path.StartsWith("git/refs/heads/auditmesh/", StringComparison.Ordinal):
                return Branches.Remove(path["git/refs/heads/".Length..]) ? Results.NoContent() : Results.UnprocessableEntity();
            case ("GET", "pulls"):
                Assert.Equal("all", request.Query["state"]);
                return Results.Json(new JsonArray([.. Requests.Where(item => $"example:{item.Branch}" == request.Query["head"] && item.Base == request.Query["base"]).Select(Show)]));
            case ("POST", "pulls"):
                return (bool)body["draft"]! && !HasDrafts ? Results.UnprocessableEntity("canary-answer")
                    : Open((string)body["head"]!, (string)body["base"]!, (string)body["title"]!, (string)body["body"]!, (bool)body["draft"]!);
            case ("PATCH", _) when path.StartsWith("pulls/", StringComparison.Ordinal):
                Assert.Equal("""{"state":"closed"}""", body.ToJsonString());
                return Close(path["pulls/".Length..]);
            default:
                throw new InvalidOperationException($"{request.Method} {path}");
        }

        static JsonObject Reference(string sha) => new() { ["object"] = new JsonObject { ["sha"] = sha } };
    }

    private IResult GitLab(HttpRequest request, string path, JsonObject body)
    {
        const string BranchPath = "repository/branches/";
        const string CommitPath = "repository/commits";
        const string FilePath = "repository/files/";
        switch (request.Method, path)
        {
            case ("GET", _) when path.StartsWith(BranchPath, StringComparison.Ordinal):
                return Branches.TryGetValue(Uri.UnescapeDataString(path[BranchPath.Length..]), out var head) ? Results.Json(new JsonObject { ["commit"] = Show(head) }) : Results.NotFound();
            case ("DELETE", _) when path.StartsWith($"{BranchPath}auditmesh%2F", StringComparison.Ordinal):
                return Branches.Remove(Uri.UnescapeDataString(path[BranchPath.Length..])) ? Results.NoContent() : Results.NotFound();
            case ("GET", _) when path.StartsWith(FilePath, StringComparison.Ordinal):
                return _trees[Commits[request.Query["ref"]!].Tree].TryGetValue(Uri.UnescapeDataString(path[FilePath.Length..]), out var entry)
                    ? Results.Json(new JsonObject { ["blob_id"] = entry.Id }) : Results.NotFound();
            case ("GET", _) when path.EndsWith("/diff", StringComparison.Ordinal):
                var commit = Commits[path[(CommitPath.Length + 1)..^"/diff".Length]];
                var before = _trees[Commits[commit.Parents[0]].Tree];
                return Results.Json(new JsonArray([.. _trees[commit.Tree].Where(item => before.GetValueOrDefault(item.Key) != item.Value)
                    .Select(static item => new JsonObject { ["old_path"] = item.Key, ["new_path"] = item.Key, ["a_mode"] = item.Value.Mode, ["b_mode"] = item.Value.Mode })]));
            case ("GET", _) when path.StartsWith($"{CommitPath}/", StringComparison.Ordinal):
                return Results.Json(Show(path[(CommitPath.Length + 1)..]));
            case ("POST", CommitPath):
                Assert.Null(body["force"]);
                var (name, parent) = ((string)body["branch"]!, (string)body["start_sha"]!);
                if (Branches.ContainsKey(name))
                {
                    return Results.BadRequest("canary-answer");
                }

                Dictionary<string, Entry> tree = new(_trees[Commits[parent].Tree]);
                foreach (var action in body["actions"]!.AsArray())
                {
                    Assert.Equal(("update", "base64"), ((string?)action!["action"], (string?)action["encoding"]));
                    var file = (string)action["file_path"]!;
                    tree[file] = tree[file] with { Id = AddBlob(Convert.FromBase64String((string)action["content"]!)) };
                }

                Branches[name] = AddCommit([parent], tree, (string)body["commit_message"]!);
                return Results.Json(Show(Branches[name]), statusCode: 201);
            case ("GET", "merge_requests"):
                return Results.Json(new JsonArray([.. Requests.Where(item => item.Branch == request.Query["source_branch"] && item.Base == request.Query["target_branch"]).Select(Show)]));
            case ("POST", "merge_requests"):
                var title = (string)body["title"]!;
                return Open((string)body["source_branch"]!, (string)body["target_branch"]!, title, (string)body["description"]!, title.StartsWith("Draft: ", StringComparison.Ordinal));
            case ("PUT", _) when path.StartsWith("merge_requests/", StringComparison.Ordinal):
                Assert.Equal("""{"state_event":"close"}""", body.ToJsonString());
                return Close(path["merge_requests/".Length..]);
            default:
                throw new InvalidOperationException($"{request.Method} {path}");
        }
    }

    private IResult Open(string branch, string target, string title, string text, bool draft)
    {
        Assert.Contains(branch, Branches.Keys);
        Requests.Add(new Request { Number = Requests.Count + 1, Branch = branch, Base = target, Title = title, Text = text, IsDraft = draft });
        return Results.Json(Show(Requests[^1]), statusCode: 201);
    }

    private IResult Close(string number)
    {
        var request = Requests.Single(item => $"{item.Number}" == number);
        request.State = "closed";
        return Results.Json(Show(request));
    }

    private JsonObject Show(Request request) => IsGitHub
        ? new JsonObject
        {
            ["number"] = request.Number,
            ["html_url"] = $"https://git.example/{Project}/pull/{request.Number}",
            ["state"] = request.State == "open" ? "open" : "closed",
            ["merged_at"] = request.State == "merged" ? "2026-12-31T00:00:00Z" : null,
            ["head"] = new JsonObject { ["ref"] = request.Branch, ["repo"] = new JsonObject { ["full_name"] = request.IsFork ? "example/fork" : Project } },
        }
        : new JsonObject
        {
            ["iid"] = request.Number,
            ["web_url"] = $"https://git.example/{Project}/-/merge_requests/{request.Number}",
            ["state"] = request.State == "open" ? "opened" : request.State,
            ["source_branch"] = request.Branch,
            ["source_project_id"] = request.IsFork ? 8 : 7,
            ["target_project_id"] = 7,
        };

    private JsonObject Show(string id)
    {
        var commit = Commits[id];
        return IsGitHub
            ? new JsonObject
            {
                ["sha"] = id,
                ["tree"] = new JsonObject { ["sha"] = commit.Tree },
                ["parents"] = new JsonArray([.. commit.Parents.Select(static item => new JsonObject { ["sha"] = item })]),
            }
            : new JsonObject { ["id"] = id, ["parent_ids"] = new JsonArray([.. commit.Parents.Select(static item => (JsonNode)item)]) };
    }

    private string AddBlob(byte[] bytes)
    {
        var id = PatchBuilder.ObjectId(bytes, 40);
        _blobs[id] = bytes;
        return id;
    }

    private string AddTree(Dictionary<string, Entry> tree)
    {
        var id = NewId();
        _trees[id] = tree;
        return id;
    }

    private string AddCommit(IReadOnlyList<string> parents, Dictionary<string, Entry> tree, string message)
    {
        var id = NewId();
        Commits[id] = new Commit(parents, AddTree(tree), message);
        return id;
    }

    private string NewId() => $"{++_next:x40}";

    public sealed record Commit(IReadOnlyList<string> Parents, string Tree, string Message);

    public sealed record Entry(string Mode, string Id);

    public sealed class Request
    {
        public required int Number { get; init; }

        public required string Branch { get; init; }

        public required string Base { get; init; }

        public required string Title { get; init; }

        public required string Text { get; init; }

        public required bool IsDraft { get; init; }

        /// <summary>It comes from another project that has a branch with the same name.</summary>
        public bool IsFork { get; init; }

        public string State { get; set; } = "open";
    }
}
