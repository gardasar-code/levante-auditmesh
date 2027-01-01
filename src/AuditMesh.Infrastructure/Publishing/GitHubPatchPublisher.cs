using System.Globalization;
using Levante.AuditMesh.Application.Publishing;
using Levante.AuditMesh.Application.Repairs;
using Levante.AuditMesh.Application.Settings;

namespace Levante.AuditMesh.Infrastructure.Publishing;

internal sealed class GitHubPatchPublisher(ProjectClient client) : RestPatchPublisher
{
    public override PublishKind Kind => PublishKind.GitHub;

    protected override async Task<(bool IsPublic, bool HasRequests)> GetProjectAsync(RepairPublishSettings target, CancellationToken ct) =>
        (!(await client.SendAsync<Project>(target, HttpMethod.Get, PathOf(target), null, ct)).Private, true);

    protected override async Task<string?> FindHeadAsync(RepairPublishSettings target, string branch, CancellationToken ct) =>
        (await client.FindAsync<Reference>(target, $"{PathOf(target)}/git/ref/heads/{Escape(branch)}", ct))?.Object.Sha;

    protected override async Task<string> WriteAsync(RepairPublishSettings target, PatchContent patch, CancellationToken ct)
    {
        var root = (await GetCommitAsync(target, patch.Base.Value, ct)).Tree.Sha;
        var tree = await GetTreeAsync(target, root, ct);
        List<object> items = [];
        foreach (var file in patch.Files)
        {
            // The mode stays, and a link is not a file.
            if (!tree.TryGetValue(file.Path, out var entry) || entry.Sha != file.BeforeId || entry.Mode is not ("100644" or "100755"))
            {
                throw Outdated();
            }

            var blob = await client.SendAsync<GitObject>(
                target, HttpMethod.Post, $"{PathOf(target)}/git/blobs", new { Content = Convert.ToBase64String(file.Content.Span), Encoding = "base64" }, ct);
            if (blob.Sha != file.AfterId)
            {
                throw new PublishException(PublishFailure.Refused, "The server stored another content than the approved one.");
            }

            items.Add(new { file.Path, entry.Mode, Type = "blob", blob.Sha });
        }

        var changed = await client.SendAsync<GitObject>(target, HttpMethod.Post, $"{PathOf(target)}/git/trees", new { BaseTree = root, Tree = items }, ct);
        var commit = await client.SendAsync<GitObject>(
            target, HttpMethod.Post, $"{PathOf(target)}/git/commits", new { patch.Message, Tree = changed.Sha, Parents = (string[])[patch.Base.Value] }, ct);
        // A branch that exists is never moved: this call only creates.
        await client.SendAsync<Reference>(target, HttpMethod.Post, $"{PathOf(target)}/git/refs", new { Ref = $"refs/heads/{patch.Branch}", commit.Sha }, ct);
        return commit.Sha;
    }

    protected override async Task<bool> IsOursAsync(RepairPublishSettings target, PatchContent patch, string commit, CancellationToken ct)
    {
        var written = await GetCommitAsync(target, commit, ct);
        if (written.Parents is not [var parent] || parent.Sha != patch.Base.Value)
        {
            return false;
        }

        var (before, after) = (await GetTreeAsync(target, (await GetCommitAsync(target, parent.Sha, ct)).Tree.Sha, ct), await GetTreeAsync(target, written.Tree.Sha, ct));
        var expected = patch.Files.ToDictionary(static file => file.Path, static file => file.AfterId);
        return before.Count == after.Count
            && after.All(item => before.TryGetValue(item.Key, out var old) && old.Mode == item.Value.Mode && item.Value.Sha == (expected.TryGetValue(item.Key, out var id) ? id : old.Sha));
    }

    protected override async Task<ChangeRequest?> FindRequestAsync(RepairPublishSettings target, string baseBranch, string branch, CancellationToken ct)
    {
        var owner = target.Project!.Split('/')[0];
        var found = await client.SendAsync<List<Request>>(
            target, HttpMethod.Get, $"{PathOf(target)}/pulls?state=all&head={Uri.EscapeDataString($"{owner}:{branch}")}&base={Uri.EscapeDataString(baseBranch)}", null, ct);
        // The filter is not trusted alone: without it the answer would be any request. A fork of the same owner can have a branch with this name too.
        return found.FirstOrDefault(item => item.Head.Ref == branch && string.Equals(item.Head.Repo?.FullName, target.Project, StringComparison.OrdinalIgnoreCase)) is { } request ? Show(request) : null;
    }

    protected override async Task<ChangeRequest> OpenAsync(RepairPublishSettings target, PatchContent patch, CancellationToken ct)
    {
        try
        {
            return await SendAsync(draft: true);
        }
        catch (PublishException exception) when (exception.Failure == PublishFailure.Invalid)
        {
            // Not every plan of GitHub has drafts for private repositories.
            return await SendAsync(draft: false);
        }

        async Task<ChangeRequest> SendAsync(bool draft) => Show(await client.SendAsync<Request>(
            target, HttpMethod.Post, $"{PathOf(target)}/pulls", new { patch.Title, patch.Body, Head = patch.Branch, Base = patch.BaseBranch, Draft = draft }, ct));
    }

    protected override Task CloseAsync(RepairPublishSettings target, string id, CancellationToken ct) =>
        client.SendAsync<Request>(target, HttpMethod.Patch, $"{PathOf(target)}/pulls/{id}", new { State = "closed" }, ct);

    protected override Task DeleteBranchAsync(RepairPublishSettings target, string branch, CancellationToken ct) =>
        client.DeleteAsync(target, $"{PathOf(target)}/git/refs/heads/{Escape(branch)}", ct);

    private Task<Commit> GetCommitAsync(RepairPublishSettings target, string id, CancellationToken ct) =>
        client.SendAsync<Commit>(target, HttpMethod.Get, $"{PathOf(target)}/git/commits/{id}", null, ct);

    private async Task<Dictionary<string, Entry>> GetTreeAsync(RepairPublishSettings target, string id, CancellationToken ct)
    {
        var tree = await client.SendAsync<Tree>(target, HttpMethod.Get, $"{PathOf(target)}/git/trees/{id}?recursive=1", null, ct);
        return tree.Truncated
            ? throw new PublishException(PublishFailure.Refused, "The repository has more files than GitHub lists at once, so the patch cannot be compared with it.")
            : tree.Items.Where(static item => item.Type != "tree").ToDictionary(static item => item.Path, StringComparer.Ordinal);
    }

    private static string PathOf(RepairPublishSettings target) => $"repos/{target.Project}";

    private static ChangeRequest Show(Request request) => new(
        request.Number.ToString(CultureInfo.InvariantCulture), request.HtmlUrl,
        request.MergedAt is not null ? RequestState.Merged : request.State == "open" ? RequestState.Open : RequestState.Closed);

    /// <param name="Private">Without this field the project counts as public.</param>
    private sealed record Project(bool Private);

    private sealed record GitObject(string Sha);

    private sealed record Reference(GitObject Object);

    private sealed record Commit(string Sha, GitObject Tree, IReadOnlyList<GitObject> Parents);

    private sealed record Entry(string Path, string Mode, string Type, string? Sha);

    private sealed record Tree(bool Truncated, [property: System.Text.Json.Serialization.JsonPropertyName("tree")] IReadOnlyList<Entry> Items);

    private sealed record Repository(string FullName);

    /// <param name="Ref">Name of the branch.</param>
    /// <param name="Repo">Null: the fork does not exist any more.</param>
    private sealed record Head(string Ref, Repository? Repo);

    private sealed record Request(long Number, string HtmlUrl, string State, DateTimeOffset? MergedAt, Head Head);
}
