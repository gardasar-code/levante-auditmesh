using System.Globalization;
using Levante.AuditMesh.Application.Access;
using Levante.AuditMesh.Application.Commands;
using Levante.AuditMesh.Application.Runs;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Access;
using Levante.AuditMesh.Domain.Runs;

namespace Levante.AuditMesh.Application.Webhooks;

public enum WebhookOutcome
{
    /// <summary>An audit of the commit is in the queue.</summary>
    Started,

    /// <summary>The commit was already reported.</summary>
    Repeated,

    /// <summary>A real event that needs no audit.</summary>
    Ignored,

    /// <summary>The daily number of audits is used up.</summary>
    Limited,

    /// <summary>The sender is not known. The reason is for the log and not for the sender.</summary>
    Refused,

    /// <summary>The signature is right, but the content is not an event of this project.</summary>
    Invalid,
}

public sealed record WebhookResult(WebhookOutcome Outcome, string Reason, Guid? RunId = null);

/// <summary>
/// Turns an event of a git server into an audit (ADR-030). An event says that a commit exists and nothing else: the repository, the
/// source, the policy, the agent and the budget come from the settings.
/// </summary>
public sealed class WebhookReceiver(ISettingsStore settings, ISecretStore secrets, IRunStore runs, RunCommands commands, TimeProvider time)
{
    /// <summary>A signed moment that is further away belongs to a recorded message.</summary>
    private static readonly TimeSpan Tolerance = TimeSpan.FromMinutes(5);

    /// <param name="workspace">From the address.</param>
    /// <param name="id">Id of the webhook, from the address.</param>
    /// <param name="header">Reads a header of the request.</param>
    /// <param name="body">The bytes as they came.</param>
    /// <param name="ct">Cancellation.</param>
    public async Task<WebhookResult> ReceiveAsync(WorkspaceId workspace, string id, Func<string, string?> header, ReadOnlyMemory<byte> body, CancellationToken ct)
    {
        var current = (await settings.ListCurrentAsync(ct)).FirstOrDefault(item => item.Id == workspace);
        if (current?.Webhooks.FirstOrDefault(item => item.Id == id) is not { Enabled: true } webhook)
        {
            return new WebhookResult(WebhookOutcome.Refused, "There is no such webhook, or it is switched off.");
        }

        if (await secrets.FindAsync(webhook.SecretRef, ct) is not { Length: > 0 } secret)
        {
            return new WebhookResult(WebhookOutcome.Refused, $"The credential '{webhook.SecretRef.Name}' is not available on the server.");
        }

        if (!IsAuthentic(webhook.Kind, secret, header, body.Span))
        {
            return new WebhookResult(WebhookOutcome.Refused, "The signature is missing, wrong or too old.");
        }

        var name = header(webhook.Kind == WebhookKind.GitHub ? "X-GitHub-Event" : "X-Gitlab-Event") ?? string.Empty;
        if (!WebhookMessage.TryParse(webhook.Kind, name, body, out var message))
        {
            return new WebhookResult(WebhookOutcome.Invalid, "The content is not an event of this server.");
        }

        return message is null ? new WebhookResult(WebhookOutcome.Ignored, "This event needs no audit.")
            : !string.Equals(message.Project, webhook.Project, StringComparison.OrdinalIgnoreCase) ? new WebhookResult(WebhookOutcome.Invalid, "The event belongs to another project.")
            : await StartAsync(current, webhook, message, ct);
    }

    private bool IsAuthentic(WebhookKind kind, string secret, Func<string, string?> header, ReadOnlySpan<byte> body)
    {
        if (kind == WebhookKind.GitHub)
        {
            return header("X-Hub-Signature-256") is { } signature && SignedMessage.IsSignedByGitHub(secret, signature, body);
        }

        if (!SignedMessage.IsStandardKey(secret))
        {
            // The older way of GitLab: the secret itself is in the request.
            return header("X-Gitlab-Token") is { } token && SignedMessage.IsSame(secret, token);
        }

        return header(SignedMessage.IdHeader) is { } id && header(SignedMessage.TimeHeader) is { } timestamp && header(SignedMessage.SignatureHeader) is { } signatures
            && long.TryParse(timestamp, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds)
            && Math.Abs(time.GetUtcNow().ToUnixTimeSeconds() - (decimal)seconds) <= (decimal)Tolerance.TotalSeconds
            && SignedMessage.IsSigned(secret, id, timestamp, signatures, body);
    }

    private async Task<WebhookResult> StartAsync(WorkspaceSettings current, WebhookSettings webhook, WebhookMessage message, CancellationToken ct)
    {
        var workspace = current.Id;
        var repository = current.Repositories.First(item => item.Id == webhook.Repository);
        var ignored = !webhook.Events.Contains(message.Event) ? "The settings do not ask for this event."
            : message.Branch != repository.Branch ? "The event concerns another branch."
            : message.Commit is null ? "There is no new commit."
            : message.Draft ? "The change is a draft."
            : message.Fork && !webhook.Forks ? "The change comes from a copy of the project."
            : null;
        if (ignored is not null)
        {
            return new WebhookResult(WebhookOutcome.Ignored, ignored);
        }

        var commit = message.Commit!.Value;
        var key = string.Create(CultureInfo.InvariantCulture, $"webhook/{webhook.Id}/{(message.Number is { } number ? $"{number}" : "push")}/{commit}");
        if (await runs.FindByKeyAsync(workspace, key, ct) is { } known)
        {
            return new WebhookResult(WebhookOutcome.Repeated, "This commit was already reported.", known.Id);
        }

        var access = new AccessContext
        {
            Actor = $"webhook/{webhook.Id}",
            Role = Role.Operator,
            Channel = AccessChannel.Internal,
            Grants = [new WorkspaceGrant { Workspace = workspace, Repositories = new HashSet<RepositoryId> { webhook.Repository } }],
        };
        if (await runs.CountRequestedAsync(workspace, access.Actor, time.GetUtcNow() - TimeSpan.FromDays(1), ct) >= webhook.MaxRunsPerDay)
        {
            return new WebhookResult(WebhookOutcome.Limited, $"The limit of {webhook.MaxRunsPerDay} audits in 24 hours is reached.");
        }

        try
        {
            var run = await commands.StartAsync(
                access,
                new StartRun
                {
                    IdempotencyKey = key,
                    Workspace = workspace,
                    Mode = RunMode.Incremental,
                    Repositories = [webhook.Repository],
                    MaxTokens = webhook.MaxTokens,
                    Commit = new ReportedCommit(Reference(webhook.Kind, repository.Branch, message.Number), commit, message.Number),
                },
                ct);
            return new WebhookResult(WebhookOutcome.Started, "The audit is in the queue.", run.Id);
        }
        catch (QueueFullException exception)
        {
            return new WebhookResult(WebhookOutcome.Limited, exception.Message);
        }
        catch (IdempotencyConflictException)
        {
            // The settings changed between two parallel deliveries of the same event.
            return new WebhookResult(WebhookOutcome.Repeated, "This commit was already reported.");
        }
    }

    /// <summary>Built here: a name from the event could point to something else.</summary>
    private static string Reference(WebhookKind kind, string branch, int? number) => number is null ? $"refs/heads/{branch}"
        : string.Create(CultureInfo.InvariantCulture, $"refs/{(kind == WebhookKind.GitHub ? "pull" : "merge-requests")}/{number}/head");
}
