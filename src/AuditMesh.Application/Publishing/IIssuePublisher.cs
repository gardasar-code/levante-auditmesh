using Levante.AuditMesh.Application.Settings;

namespace Levante.AuditMesh.Application.Publishing;

public enum PublishFailure
{
    /// <summary>No answer or a failure of the server. It is not known whether something was written.</summary>
    Unavailable,

    /// <summary>The server asks to wait. Nothing was written.</summary>
    Limited,

    /// <summary>Credential, permission or address. Only a person can help.</summary>
    Refused,

    /// <summary>What was asked for is not there, or the credential cannot see it.</summary>
    Missing,

    /// <summary>The server does not accept the text.</summary>
    Invalid,

    /// <summary>The target is not in the state the approval was given for. Nothing was written.</summary>
    Outdated,
}

/// <summary>The message is our own and never repeats an answer of the server.</summary>
public sealed class PublishException(PublishFailure failure, string message, TimeSpan? retryAfter = null) : Exception(message)
{
    public PublishFailure Failure { get; } = failure;

    public TimeSpan? RetryAfter { get; } = retryAfter;
}

/// <param name="Id">Number in the tracker.</param>
/// <param name="Url">For people.</param>
/// <param name="Closed">State in the tracker.</param>
/// <param name="LabelsMissing">The tracker did not take all labels.</param>
public sealed record PublishedIssue(string Id, string Url, bool Closed, bool LabelsMissing = false);

/// <summary>One kind of tracker. An operation runs once; repeating is decided outside.</summary>
public interface IIssuePublisher
{
    PublishKind Kind { get; }

    /// <summary>Names the place in the tracker, without a credential. Issues are remembered under this name.</summary>
    string Describe(PublishTargetSettings target);

    /// <summary>The issue of this installation that carries the marker of the finding.</summary>
    Task<PublishedIssue?> FindAsync(PublishTargetSettings target, Guid findingId, CancellationToken ct);

    /// <returns>Null: the tracker has no such issue any more. A missing permission is an error instead.</returns>
    Task<PublishedIssue?> GetAsync(PublishTargetSettings target, string id, CancellationToken ct);

    Task<PublishedIssue> CreateAsync(PublishTargetSettings target, IssueContent content, CancellationToken ct);

    /// <summary>Replaces title and body, adds the labels and opens or closes the issue. Comments of people stay.</summary>
    Task<PublishedIssue> UpdateAsync(PublishTargetSettings target, string id, IssueContent content, CancellationToken ct);
}
