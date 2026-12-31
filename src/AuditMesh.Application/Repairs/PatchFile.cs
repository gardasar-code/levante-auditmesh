using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Repairs;

namespace Levante.AuditMesh.Application.Repairs;

/// <summary>
/// The patch as a file. An approval is valid for its hash, so everything that is published is in here or follows from it: the commit, the
/// place, the edits and the ids of the contents before and after.
/// </summary>
/// <param name="SchemaVersion">Version of this file.</param>
/// <param name="PatchId">The patch. Its branch has this id in the name.</param>
/// <param name="FindingId">What it repairs.</param>
/// <param name="Rule">Rule of the finding.</param>
/// <param name="Title">Title of the finding.</param>
/// <param name="Repository">Where the change belongs.</param>
/// <param name="Commit">The only commit it is for.</param>
/// <param name="Destination">Where it can be published. Null: nowhere.</param>
/// <param name="Summary">Words of the agent, not checked by anybody.</param>
/// <param name="Edits">The change.</param>
/// <param name="Files">Contents before and after.</param>
/// <param name="Diff">For people.</param>
/// <param name="Check">What the test shows.</param>
/// <param name="CheckReason">In our own words.</param>
/// <param name="Test">SHA-256 of the file with the test. Null: it was not run.</param>
/// <param name="Image">Digest of the image the test ran in.</param>
public sealed record PatchFile(
    int SchemaVersion, Guid PatchId, Guid FindingId, string Rule, string Title, RepositoryId Repository, CommitSha Commit, string? Destination, string Summary,
    IReadOnlyList<RepairEdit> Edits, IReadOnlyList<PatchFile.Change> Files, string Diff, PatchCheck Check, string CheckReason, string? Test, string? Image)
{
    public const string MediaType = "application/vnd.auditmesh.patch+json";

    public sealed record Change(string Path, string BeforeId, string AfterId);
}
