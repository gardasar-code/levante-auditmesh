using System.Globalization;
using Levante.AuditMesh.Application.Publishing;
using Levante.AuditMesh.Application.Repairs;
using Levante.AuditMesh.Application.Settings;

namespace Levante.AuditMesh.Infrastructure.Publishing;

internal sealed class GitLabPatchPublisher(ProjectClient client) : RestPatchPublisher
{
    public override PublishKind Kind => PublishKind.GitLab;

    protected override async Task<(bool IsPublic, bool HasRequests)> GetProjectAsync(RepairPublishSettings target, CancellationToken ct)
    {
        var project = await client.SendAsync<Project>(target, HttpMethod.Get, PathOf(target), null, ct);
        return (project.Visibility is not ("private" or "internal"), project.MergeRequestsAccessLevel != "disabled");
    }

    protected override async Task<string?> FindHeadAsync(RepairPublishSettings target, string branch, CancellationToken ct) =>
        (await client.FindAsync<Branch>(target, $"{PathOf(target)}/repository/branches/{Uri.EscapeDataString(branch)}", ct))?.Commit.Id;

    protected override async Task<string> WriteAsync(RepairPublishSettings target, PatchContent patch, CancellationToken ct)
    {
        foreach (var file in patch.Files)
        {
            if (await FindBlobAsync(target, file.Path, patch.Base.Value, ct) != file.BeforeId)
            {
                throw Outdated();
            }
        }

        // With start_sha the branch is a new one. Without force a branch that exists is an error.
        var commit = await client.SendAsync<Commit>(
            target,
            HttpMethod.Post,
            $"{PathOf(target)}/repository/commits",
            new
            {
                patch.Branch,
                CommitMessage = patch.Message,
                StartSha = patch.Base.Value,
                Actions = patch.Files.Select(static file => new { Action = "update", FilePath = file.Path, Content = Convert.ToBase64String(file.Content.Span), Encoding = "base64" }),
            },
            ct);
        return commit.Id;
    }

    protected override async Task<bool> IsOursAsync(RepairPublishSettings target, PatchContent patch, string commit, CancellationToken ct)
    {
        var written = await client.SendAsync<Commit>(target, HttpMethod.Get, $"{PathOf(target)}/repository/commits/{commit}", null, ct);
        if (written.ParentIds is not [var parent] || parent != patch.Base.Value)
        {
            return false;
        }

        // One more than a patch can have is enough to see that there are others.
        var changes = await client.SendAsync<List<Change>>(target, HttpMethod.Get, $"{PathOf(target)}/repository/commits/{commit}/diff?per_page={PatchBuilder.MaxFiles + 1}", null, ct);
        if (changes.Exists(static item => item.AMode != item.BMode || item.OldPath != item.NewPath)
            || !changes.Select(static item => item.NewPath).ToHashSet(StringComparer.Ordinal).SetEquals(patch.Files.Select(static file => file.Path)))
        {
            return false;
        }

        foreach (var file in patch.Files)
        {
            if (await FindBlobAsync(target, file.Path, commit, ct) != file.AfterId)
            {
                return false;
            }
        }

        return true;
    }

    protected override async Task<ChangeRequest?> FindRequestAsync(RepairPublishSettings target, string baseBranch, string branch, CancellationToken ct)
    {
        var found = await client.SendAsync<List<Request>>(
            target, HttpMethod.Get, $"{PathOf(target)}/merge_requests?state=all&source_branch={Uri.EscapeDataString(branch)}&target_branch={Uri.EscapeDataString(baseBranch)}", null, ct);
        // The filter is not trusted alone: without it the answer would be any request. And everybody can name a branch of a fork like ours.
        return found.Find(item => item.SourceBranch == branch && item.SourceProjectId is { } source && source == item.TargetProjectId) is { } request ? Show(request) : null;
    }

    /// <summary>GitLab marks a draft in the title.</summary>
    protected override async Task<ChangeRequest> OpenAsync(RepairPublishSettings target, PatchContent patch, CancellationToken ct) => Show(await client.SendAsync<Request>(
        target,
        HttpMethod.Post,
        $"{PathOf(target)}/merge_requests",
        new { SourceBranch = patch.Branch, TargetBranch = patch.BaseBranch, Title = $"Draft: {patch.Title}", Description = patch.Body },
        ct));

    protected override Task CloseAsync(RepairPublishSettings target, string id, CancellationToken ct) =>
        client.SendAsync<Request>(target, HttpMethod.Put, $"{PathOf(target)}/merge_requests/{id}", new { StateEvent = "close" }, ct);

    protected override Task DeleteBranchAsync(RepairPublishSettings target, string branch, CancellationToken ct) =>
        client.DeleteAsync(target, $"{PathOf(target)}/repository/branches/{Uri.EscapeDataString(branch)}", ct);

    private async Task<string?> FindBlobAsync(RepairPublishSettings target, string path, string commit, CancellationToken ct) =>
        (await client.FindAsync<StoredFile>(target, $"{PathOf(target)}/repository/files/{Uri.EscapeDataString(path)}?ref={commit}", ct))?.BlobId;

    private static string PathOf(RepairPublishSettings target) => $"projects/{Uri.EscapeDataString(target.Project!)}";

    private static ChangeRequest Show(Request request) => new(
        request.Iid.ToString(CultureInfo.InvariantCulture), request.WebUrl,
        request.State switch
        {
            "merged" => RequestState.Merged,
            // Locked is the moment of a merge.
            "locked" => throw new PublishException(PublishFailure.Unavailable, "The merge request is being merged at this moment."),
            "opened" => RequestState.Open,
            _ => RequestState.Closed,
        });

    /// <param name="Visibility">Without it the project counts as public.</param>
    /// <param name="MergeRequestsAccessLevel">Who may use merge requests.</param>
    private sealed record Project(string? Visibility, string? MergeRequestsAccessLevel);

    private sealed record Commit(string Id, IReadOnlyList<string>? ParentIds);

    private sealed record Branch(Commit Commit);

    private sealed record StoredFile(string BlobId);

    private sealed record Change(string OldPath, string NewPath, string? AMode, string? BMode);

    private sealed record Request(long Iid, string WebUrl, string State, string SourceBranch, long? SourceProjectId, long? TargetProjectId);
}
