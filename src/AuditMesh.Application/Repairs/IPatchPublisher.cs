using Levante.AuditMesh.Application.Publishing;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Domain;

namespace Levante.AuditMesh.Application.Repairs;

/// <param name="BaseBranch">Branch the change is proposed for.</param>
/// <param name="Base">The commit it has to have.</param>
/// <param name="Branch">New branch.</param>
/// <param name="Message">Message of the commit.</param>
/// <param name="Title">Title of the request.</param>
/// <param name="Body">Markdown.</param>
/// <param name="Files">New contents.</param>
public sealed record PatchContent(string BaseBranch, CommitSha Base, string Branch, string Message, string Title, string Body, IReadOnlyList<ChangedFile> Files);

/// <param name="Id">Number of the request.</param>
/// <param name="Url">For people.</param>
/// <param name="Commit">The commit that was written.</param>
public sealed record PublishedPatch(string Id, string Url, string Commit);

public enum PatchRemoval
{
    Removed,

    /// <summary>The request is closed. Somebody added commits to the branch, so it stays.</summary>
    BranchKept,

    /// <summary>It is a part of the branch already. Nothing was changed.</summary>
    Merged,
}

/// <summary>
/// One kind of git server. It writes one new branch and one request and knows no way to merge, to force or to write to another branch.
/// </summary>
public interface IPatchPublisher
{
    PublishKind Kind { get; }

    /// <summary>Names the project, without a credential.</summary>
    string Describe(RepairPublishSettings target);

    /// <summary>A repeated attempt goes on where the last one ended.</summary>
    /// <exception cref="PublishException">With <see cref="PublishFailure.Outdated"/> when the base branch has another commit.</exception>
    Task<PublishedPatch> PublishAsync(RepairPublishSettings target, PatchContent patch, CancellationToken ct);

    /// <param name="target">Where.</param>
    /// <param name="baseBranch">Branch the change was proposed for.</param>
    /// <param name="branch">Branch of the patch.</param>
    /// <param name="patch">What was approved, without the contents of the files. Null: it is not stored any more.</param>
    /// <param name="commit">The commit that was written. Null: nobody knows whether there is one.</param>
    /// <param name="ct">Cancellation.</param>
    Task<PatchRemoval> WithdrawAsync(RepairPublishSettings target, string baseBranch, string branch, PatchContent? patch, string? commit, CancellationToken ct);
}
