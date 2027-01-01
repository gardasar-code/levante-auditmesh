using Levante.AuditMesh.Application.Publishing;
using Levante.AuditMesh.Application.Repairs;
using Levante.AuditMesh.Application.Settings;

namespace Levante.AuditMesh.Infrastructure.Publishing;

/// <summary>
/// What GitHub and GitLab have in common when a patch is published (ADR-036). The branch is looked at first, so a repeated attempt writes
/// nothing twice. There is no call here that merges, forces or changes a branch that exists.
/// </summary>
internal abstract class RestPatchPublisher : IPatchPublisher
{
    public abstract PublishKind Kind { get; }

    public string Describe(RepairPublishSettings target) => ProjectClient.DescribeAddress(target);

    public async Task<PublishedPatch> PublishAsync(RepairPublishSettings target, PatchContent patch, CancellationToken ct)
    {
        await CheckProjectAsync(target, ct);
        var commit = await FindHeadAsync(target, patch.Branch, ct);
        if (commit is null)
        {
            await CheckBaseAsync(target, patch, ct);
            commit = await WriteAsync(target, patch, ct);
        }

        if (!await IsOursAsync(target, patch, commit, ct))
        {
            throw new PublishException(PublishFailure.Refused, "The branch of the patch exists with another content. Somebody has to look at it.");
        }

        if (await FindRequestAsync(target, patch.BaseBranch, patch.Branch, ct) is not { } request)
        {
            try
            {
                await CheckBaseAsync(target, patch, ct);
            }
            catch (PublishException exception) when (exception.Failure == PublishFailure.Outdated)
            {
                await DeleteBranchAsync(target, patch.Branch, ct);
                throw;
            }

            request = await OpenAsync(target, patch, ct);
        }

        return new PublishedPatch(request.Id, ProjectClient.CheckUrl(request.Url), commit);
    }

    public async Task<PatchRemoval> WithdrawAsync(RepairPublishSettings target, string baseBranch, string branch, PatchContent? patch, string? commit, CancellationToken ct)
    {
        await CheckProjectAsync(target, ct);
        var request = await FindRequestAsync(target, baseBranch, branch, ct);
        if (request is { State: RequestState.Merged })
        {
            return PatchRemoval.Merged;
        }

        if (request is { State: RequestState.Open })
        {
            await CloseAsync(target, request.Id, ct);
        }

        if (await FindHeadAsync(target, branch, ct) is not { } head)
        {
            return PatchRemoval.Removed;
        }

        // An attempt that failed half way left a branch whose commit nobody noted. Then its content tells whose it is.
        if (commit is null ? patch is null || !await IsOursAsync(target, patch, head, ct) : head != commit)
        {
            return PatchRemoval.BranchKept;
        }

        await DeleteBranchAsync(target, branch, ct);
        return PatchRemoval.Removed;
    }

    protected enum RequestState
    {
        Open,
        Closed,
        Merged,
    }

    protected sealed record ChangeRequest(string Id, string Url, RequestState State);

    protected abstract Task<(bool IsPublic, bool HasRequests)> GetProjectAsync(RepairPublishSettings target, CancellationToken ct);

    /// <returns>Null: there is no such branch.</returns>
    protected abstract Task<string?> FindHeadAsync(RepairPublishSettings target, string branch, CancellationToken ct);

    /// <summary>Creates the branch with one commit on the base. Fails when a file is not the one the patch was made for.</summary>
    /// <returns>The commit.</returns>
    protected abstract Task<string> WriteAsync(RepairPublishSettings target, PatchContent patch, CancellationToken ct);

    /// <summary>The commit continues the base and changes exactly the files of the patch into exactly their new contents.</summary>
    protected abstract Task<bool> IsOursAsync(RepairPublishSettings target, PatchContent patch, string commit, CancellationToken ct);

    /// <summary>The request for the branch in any state.</summary>
    protected abstract Task<ChangeRequest?> FindRequestAsync(RepairPublishSettings target, string baseBranch, string branch, CancellationToken ct);

    /// <summary>As a draft, when the server has drafts.</summary>
    protected abstract Task<ChangeRequest> OpenAsync(RepairPublishSettings target, PatchContent patch, CancellationToken ct);

    protected abstract Task CloseAsync(RepairPublishSettings target, string id, CancellationToken ct);

    protected abstract Task DeleteBranchAsync(RepairPublishSettings target, string branch, CancellationToken ct);

    protected static PublishException Outdated() => new(PublishFailure.Outdated, "The branch has another commit than the one the patch was made for.");

    /// <summary>A name of a branch can have slashes, which are a part of the path at GitHub.</summary>
    protected static string Escape(string path) => string.Join('/', path.Split('/').Select(Uri.EscapeDataString));

    private async Task CheckBaseAsync(RepairPublishSettings target, PatchContent patch, CancellationToken ct)
    {
        var head = await FindHeadAsync(target, patch.BaseBranch, ct) ?? throw new PublishException(PublishFailure.Refused, "The project has no branch with the name in the settings.");
        if (head != patch.Base.Value)
        {
            throw Outdated();
        }
    }

    private async Task CheckProjectAsync(RepairPublishSettings target, CancellationToken ct)
    {
        (bool IsPublic, bool HasRequests) project;
        try
        {
            project = await GetProjectAsync(target, ct);
        }
        catch (PublishException exception) when (exception.Failure == PublishFailure.Missing)
        {
            throw new PublishException(PublishFailure.Refused, "The project does not exist, or the credential cannot see it.");
        }

        if (project.IsPublic && !target.AllowPublic)
        {
            throw new PublishException(PublishFailure.Refused, "Everybody can read this project. The settings have to allow that with allowPublic.");
        }

        if (!project.HasRequests)
        {
            throw new PublishException(PublishFailure.Refused, "Merge requests are switched off in the project.");
        }
    }
}
