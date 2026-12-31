using System.Globalization;
using System.Text.Json;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Domain;

namespace Levante.AuditMesh.Application.Webhooks;

/// <summary>What is taken from an event. Titles, descriptions, names of people and addresses are never read.</summary>
/// <param name="Event">What happened.</param>
/// <param name="Project">Full name of the project the event belongs to.</param>
/// <param name="Branch">The branch that has the commit, for a proposal the branch it goes into.</param>
/// <param name="Commit">The new commit. Null: there is none.</param>
/// <param name="Number">Number of the pull or merge request.</param>
/// <param name="Fork">The change comes from a copy of the project.</param>
/// <param name="Draft">Its author has not finished it.</param>
public sealed record WebhookMessage(WebhookEvent Event, string Project, string Branch, CommitSha? Commit, int? Number = null, bool Fork = false, bool Draft = false)
{
    private const string BranchPrefix = "refs/heads/";

    /// <param name="kind">The server.</param>
    /// <param name="name">Name of the event from the header.</param>
    /// <param name="body">JSON.</param>
    /// <param name="message">Null: a real event that is of no interest here.</param>
    /// <returns>False: this is not an event of this server.</returns>
    public static bool TryParse(WebhookKind kind, string name, ReadOnlyMemory<byte> body, out WebhookMessage? message)
    {
        message = null;
        try
        {
            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;
            message = (kind, name) switch
            {
                (WebhookKind.GitHub, "push") => Push(root, "repository", "full_name", "after"),
                (WebhookKind.GitHub, "pull_request") => PullRequest(root),
                (WebhookKind.GitLab, "Push Hook") => Push(root, "project", "path_with_namespace", "after"),
                (WebhookKind.GitLab, "Merge Request Hook") => MergeRequest(root),
                _ => null,
            };
            return true;
        }
        catch (Exception exception) when (exception is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            return false;
        }
    }

    private static WebhookMessage? Push(JsonElement root, string project, string projectName, string commit)
    {
        var name = Text(root, "ref");
        return name.StartsWith(BranchPrefix, StringComparison.Ordinal)
            ? new WebhookMessage(WebhookEvent.Push, Text(root.GetProperty(project), projectName), name[BranchPrefix.Length..], ReadCommit(Text(root, commit)))
            : null;
    }

    private static WebhookMessage? PullRequest(JsonElement root)
    {
        var request = root.GetProperty("pull_request");
        var (head, target) = (request.GetProperty("head"), request.GetProperty("base"));
        var project = Text(target.GetProperty("repo"), "full_name");
        return Text(root, "action") is not ("opened" or "synchronize" or "reopened" or "ready_for_review") ? null : new WebhookMessage(
            WebhookEvent.Proposal,
            project,
            Text(target, "ref"),
            ReadCommit(Text(head, "sha")),
            ReadNumber(root, "number"),
            // The copy can be deleted already.
            Fork: head.GetProperty("repo") is not { ValueKind: JsonValueKind.Object } source || !string.Equals(Text(source, "full_name"), project, StringComparison.OrdinalIgnoreCase),
            Draft: request.GetProperty("draft").GetBoolean());
    }

    private static WebhookMessage? MergeRequest(JsonElement root)
    {
        var request = root.GetProperty("object_attributes");
        var action = request.TryGetProperty("action", out var value) ? value.GetString() : null;
        // An update without "oldrev" changed only the texts, unless it ended the draft.
        var relevant = action is "open" or "reopen" || (action == "update" && (request.TryGetProperty("oldrev", out _) || EndsDraft(root)));
        return !relevant ? null : new WebhookMessage(
            WebhookEvent.Proposal,
            Text(root.GetProperty("project"), "path_with_namespace"),
            Text(request, "target_branch"),
            ReadCommit(Text(request.GetProperty("last_commit"), "id")),
            ReadNumber(request, "iid"),
            Fork: request.GetProperty("source_project_id").GetInt64() != request.GetProperty("target_project_id").GetInt64(),
            Draft: request.TryGetProperty("draft", out var draft) && draft.GetBoolean());
    }

    private static bool EndsDraft(JsonElement root) =>
        root.TryGetProperty("changes", out var changes) && changes.TryGetProperty("draft", out var draft)
        && draft.TryGetProperty("current", out var current) && current.ValueKind == JsonValueKind.False;

    /// <summary>Zeros stand for a deleted branch.</summary>
    private static CommitSha? ReadCommit(string text) => text.All(static symbol => symbol == '0') ? null : CommitSha.Parse(text);

    private static int ReadNumber(JsonElement parent, string name) => parent.GetProperty(name).GetInt32() is > 0 and var number
        ? number
        : throw new FormatException(string.Create(CultureInfo.InvariantCulture, $"{name} has to be positive."));

    private static string Text(JsonElement parent, string name) => parent.GetProperty(name).GetString() ?? throw new FormatException($"{name} is empty.");
}
