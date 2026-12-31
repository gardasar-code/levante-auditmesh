using System.Globalization;
using System.Net.Http.Headers;
using Levante.AuditMesh.Application;
using Levante.AuditMesh.Application.Publishing;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Infrastructure.Integrations;

namespace Levante.AuditMesh.Infrastructure.Publishing;

internal sealed class GitLabPublisher(OutgoingHttp http, ISecretStore secrets) : RestPublisher(http, secrets)
{
    public override PublishKind Kind => PublishKind.GitLab;

    protected override string DefaultUrl => "https://gitlab.com/api/v4";

    protected override void Authorize(HttpRequestHeaders headers, string token) => headers.Add("PRIVATE-TOKEN", token);

    protected override async Task<TrackerAccount> GetAuthorAsync(PublishTargetSettings target, CancellationToken ct)
    {
        var user = await SendAsync<User>(target, HttpMethod.Get, "user", null, ct);
        return new TrackerAccount(user.Id, user.Username ?? string.Empty);
    }

    protected override async Task<TrackerProject> GetProjectAsync(PublishTargetSettings target, CancellationToken ct)
    {
        var project = await SendAsync<Project>(target, HttpMethod.Get, PathOf(target), null, ct);
        return new TrackerProject(project.Visibility is not ("private" or "internal"), project.IssuesAccessLevel != "disabled");
    }

    protected override async Task<IReadOnlyList<TrackerIssue>> ListAsync(PublishTargetSettings target, TrackerAccount author, int page, CancellationToken ct)
    {
        var path = string.Create(
            CultureInfo.InvariantCulture, $"{PathOf(target)}/issues?state=all&scope=all&author_id={author.Id}&order_by=created_at&sort=desc&per_page={PageSize}&page={page}");
        return [.. (await SendAsync<List<Issue>>(target, HttpMethod.Get, path, null, ct)).Select(static item => new TrackerIssue(item.Author.Id, item.Description ?? string.Empty, Show(item)))];
    }

    protected override async Task<PublishedIssue> ReadAsync(PublishTargetSettings target, string id, CancellationToken ct) =>
        Show(await SendAsync<Issue>(target, HttpMethod.Get, PathOf(target, id), null, ct));

    protected override async Task<PublishedIssue> WriteAsync(PublishTargetSettings target, IssueContent content, CancellationToken ct) => Show(
        await SendAsync<Issue>(target, HttpMethod.Post, $"{PathOf(target)}/issues", new { content.Title, Description = content.Body, Labels = Join(content) }, ct), content);

    protected override async Task<PublishedIssue> WriteAsync(PublishTargetSettings target, PublishedIssue current, IssueContent content, CancellationToken ct) => Show(
        await SendAsync<Issue>(
            target, HttpMethod.Put, PathOf(target, current.Id),
            new { content.Title, Description = content.Body, AddLabels = Join(content), StateEvent = content.Closed == current.Closed ? null : content.Closed ? "close" : "reopen" }, ct),
        content);

    /// <summary>The settings allow no comma in a label.</summary>
    private static string? Join(IssueContent content) => content.Labels.Count == 0 ? null : string.Join(',', content.Labels);

    private static string PathOf(PublishTargetSettings target) => $"projects/{Uri.EscapeDataString(target.Project!)}";

    private static string PathOf(PublishTargetSettings target, string id) => $"{PathOf(target)}/issues/{Uri.EscapeDataString(id)}";

    private static PublishedIssue Show(Issue issue) => new(issue.Iid.ToString(CultureInfo.InvariantCulture), CheckUrl(issue.WebUrl), issue.State == "closed");

    private static PublishedIssue Show(Issue issue, IssueContent content) => Show(issue) with { LabelsMissing = AreLabelsMissing(content, issue.Labels ?? []) };

    private sealed record User(long Id, string? Username);

    private sealed record Project(string? Visibility, string? IssuesAccessLevel);

    private sealed record Issue(long Iid, string WebUrl, string State, string? Description, User Author, IReadOnlyList<string>? Labels);
}
