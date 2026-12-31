using Levante.AuditMesh.Application.Publishing;
using Levante.AuditMesh.Application.Settings;

namespace Levante.AuditMesh.Infrastructure.Publishing;

/// <summary>
/// What GitHub and GitLab have in common (ADR-031). An answer is data: only a few fields are read, and none of its texts gets into a message.
/// </summary>
internal abstract class RestPublisher(ProjectClient client) : IIssuePublisher
{
    protected const int PageSize = 100;

    /// <summary>The newest come first, so a repeated attempt finds its issue on the first page. The others only help after a lost database.</summary>
    private const int MaxPages = 20;

    public abstract PublishKind Kind { get; }

    public string Describe(PublishTargetSettings target) => ProjectClient.Describe(target);

    public async Task<PublishedIssue?> FindAsync(PublishTargetSettings target, Guid findingId, CancellationToken ct)
    {
        var marker = IssueText.Marker(findingId);
        var author = await GetAuthorAsync(target, ct);
        for (var page = 1; page <= MaxPages; page++)
        {
            var issues = await ListAsync(target, author, page, ct);
            // Anybody can write a mark into an issue of their own.
            if (issues.FirstOrDefault(item => item.AuthorId == author.Id && item.Text.Contains(marker, StringComparison.Ordinal)) is { } found)
            {
                return found.Issue;
            }

            if (issues.Count < PageSize)
            {
                break;
            }
        }

        return null;
    }

    public async Task<PublishedIssue?> GetAsync(PublishTargetSettings target, string id, CancellationToken ct)
    {
        try
        {
            return await ReadAsync(target, id, ct);
        }
        catch (PublishException exception) when (exception.Failure == PublishFailure.Missing)
        {
            // Servers also say "not found" when a permission is gone. Then the list cannot be read either.
            await CheckProjectAsync(target, ct);
            await ListAsync(target, await GetAuthorAsync(target, ct), 1, ct);
            return null;
        }
    }

    public async Task<PublishedIssue> CreateAsync(PublishTargetSettings target, IssueContent content, CancellationToken ct)
    {
        await CheckProjectAsync(target, ct);
        return await WriteAsync(target, content, ct);
    }

    public async Task<PublishedIssue> UpdateAsync(PublishTargetSettings target, string id, IssueContent content, CancellationToken ct)
    {
        await CheckProjectAsync(target, ct);
        return await GetAsync(target, id, ct) is { } current
            ? await WriteAsync(target, current, content, ct)
            : throw new PublishException(PublishFailure.Missing, "The issue does not exist in the tracker any more. A new plan creates another one.");
    }

    /// <summary>The account of the credential.</summary>
    protected abstract Task<TrackerAccount> GetAuthorAsync(PublishTargetSettings target, CancellationToken ct);

    protected abstract Task<TrackerProject> GetProjectAsync(PublishTargetSettings target, CancellationToken ct);

    /// <summary>Issues of the account in every state, the newest first. A full page has <see cref="PageSize"/> items, whatever they are.</summary>
    protected abstract Task<IReadOnlyList<TrackerIssue>> ListAsync(PublishTargetSettings target, TrackerAccount author, int page, CancellationToken ct);

    protected abstract Task<PublishedIssue> ReadAsync(PublishTargetSettings target, string id, CancellationToken ct);

    protected abstract Task<PublishedIssue> WriteAsync(PublishTargetSettings target, IssueContent content, CancellationToken ct);

    protected abstract Task<PublishedIssue> WriteAsync(PublishTargetSettings target, PublishedIssue current, IssueContent content, CancellationToken ct);

    protected Task<T> SendAsync<T>(PublishTargetSettings target, HttpMethod method, string path, object? body, CancellationToken ct) => client.SendAsync<T>(target, method, path, body, ct);

    /// <returns>The tracker left out at least one label. It does so without an error when a right is missing.</returns>
    protected static bool AreLabelsMissing(IssueContent content, IEnumerable<string> labels) => content.Labels.Except(labels, StringComparer.OrdinalIgnoreCase).Any();

    private async Task CheckProjectAsync(PublishTargetSettings target, CancellationToken ct)
    {
        TrackerProject project;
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

        if (!project.HasIssues)
        {
            throw new PublishException(PublishFailure.Refused, "Issues are switched off in the project.");
        }
    }
}

internal sealed record TrackerAccount(long Id, string Name);

/// <param name="IsPublic">Also true when the server does not say it.</param>
/// <param name="HasIssues">Issues are switched on.</param>
internal sealed record TrackerProject(bool IsPublic, bool HasIssues);

internal sealed record TrackerIssue(long AuthorId, string Text, PublishedIssue Issue);
