using System.Globalization;
using System.Net.Http.Headers;
using System.Text.Json;
using Levante.AuditMesh.Application;
using Levante.AuditMesh.Application.Publishing;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Infrastructure.Integrations;

namespace Levante.AuditMesh.Infrastructure.Publishing;

internal sealed class GitHubPublisher(OutgoingHttp http, ISecretStore secrets) : RestPublisher(http, secrets)
{
    public override PublishKind Kind => PublishKind.GitHub;

    protected override string DefaultUrl => "https://api.github.com";

    protected override void Authorize(HttpRequestHeaders headers, string token)
    {
        headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        headers.Add("X-GitHub-Api-Version", "2022-11-28");
    }

    protected override async Task<TrackerAccount> GetAuthorAsync(PublishTargetSettings target, CancellationToken ct)
    {
        var user = await SendAsync<User>(target, HttpMethod.Get, "user", null, ct);
        return new TrackerAccount(user.Id, user.Login);
    }

    protected override async Task<TrackerProject> GetProjectAsync(PublishTargetSettings target, CancellationToken ct)
    {
        var project = await SendAsync<Project>(target, HttpMethod.Get, $"repos/{target.Project}", null, ct);
        return new TrackerProject(!project.Private, project.HasIssues);
    }

    protected override async Task<IReadOnlyList<TrackerIssue>> ListAsync(PublishTargetSettings target, TrackerAccount author, int page, CancellationToken ct)
    {
        var path = string.Create(
            CultureInfo.InvariantCulture,
            $"repos/{target.Project}/issues?state=all&creator={Uri.EscapeDataString(author.Name)}&sort=created&direction=desc&per_page={PageSize}&page={page}");
        // GitHub lists pull requests as issues. Without their text none of them fits.
        return [.. (await SendAsync<List<Issue>>(target, HttpMethod.Get, path, null, ct))
            .Select(static item => new TrackerIssue(item.User?.Id ?? 0, item.PullRequest is null ? item.Body ?? string.Empty : string.Empty, Show(item)))];
    }

    protected override async Task<PublishedIssue> ReadAsync(PublishTargetSettings target, string id, CancellationToken ct) =>
        Show(await SendAsync<Issue>(target, HttpMethod.Get, PathOf(target, id), null, ct));

    protected override async Task<PublishedIssue> WriteAsync(PublishTargetSettings target, IssueContent content, CancellationToken ct)
    {
        var issue = await SendAsync<Issue>(target, HttpMethod.Post, $"repos/{target.Project}/issues", new { content.Title, content.Body, content.Labels }, ct);
        return Show(issue) with { LabelsMissing = AreLabelsMissing(content, NamesOf(issue.Labels)) };
    }

    protected override async Task<PublishedIssue> WriteAsync(PublishTargetSettings target, PublishedIssue current, IssueContent content, CancellationToken ct)
    {
        var issue = await SendAsync<Issue>(
            target, HttpMethod.Patch, PathOf(target, current.Id), new { content.Title, content.Body, State = content.Closed ? "closed" : "open" }, ct);
        var missing = AreLabelsMissing(content, NamesOf(issue.Labels));
        if (missing)
        {
            try
            {
                // Labels in the request above would replace those of people.
                missing = AreLabelsMissing(content, NamesOf(await SendAsync<List<JsonElement>>(target, HttpMethod.Post, $"{PathOf(target, current.Id)}/labels", new { content.Labels }, ct)));
            }
            catch (PublishException exception) when (exception.Failure is PublishFailure.Refused or PublishFailure.Missing)
            {
                // The text is written. The missing right is shown with the delivery.
            }
        }

        return Show(issue) with { LabelsMissing = missing };
    }

    private static string PathOf(PublishTargetSettings target, string id) => $"repos/{target.Project}/issues/{Uri.EscapeDataString(id)}";

    private static PublishedIssue Show(Issue issue) => new(issue.Number.ToString(CultureInfo.InvariantCulture), CheckUrl(issue.HtmlUrl), issue.State == "closed");

    /// <summary>A label is an object or only a name.</summary>
    private static IEnumerable<string> NamesOf(IReadOnlyList<JsonElement>? labels) => (labels ?? []).Select(static label => label.ValueKind switch
    {
        JsonValueKind.String => label.GetString(),
        JsonValueKind.Object when label.TryGetProperty("name", out var name) && name.ValueKind == JsonValueKind.String => name.GetString(),
        _ => null,
    }).OfType<string>();

    private sealed record User(long Id, string Login);

    /// <param name="Private">Internal projects of a company are private too. Without this field the project counts as public.</param>
    /// <param name="HasIssues">Issues are switched on.</param>
    private sealed record Project(bool Private, bool HasIssues);

    private sealed record Issue(long Number, string HtmlUrl, string State, string? Body, User? User, IReadOnlyList<JsonElement>? Labels, JsonElement? PullRequest);
}
