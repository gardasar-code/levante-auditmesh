using System.Security.Cryptography;
using System.Text.Json;
using Levante.AuditMesh.Application.Access;
using Levante.AuditMesh.Application.Commands;
using Levante.AuditMesh.Application.Findings;
using Levante.AuditMesh.Application.Queries;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Access;
using Levante.AuditMesh.Domain.Findings;
using Levante.AuditMesh.Domain.Publishing;

namespace Levante.AuditMesh.Application.Publishing;

/// <summary>Writes the texts and shows them. It calls nobody outside.</summary>
/// <param name="IdempotencyKey">Chosen by the caller.</param>
/// <param name="Workspace">Workspace of the findings.</param>
/// <param name="Target">Id in the settings.</param>
/// <param name="Findings">Empty: everything that has changed since the last publication.</param>
public sealed record PreparePublication(string IdempotencyKey, WorkspaceId Workspace, string Target, IReadOnlyList<Guid> Findings) : ICommand
{
    public static string Name => "publication.prepare";

    public string Subject => $"{Workspace}/{Target}";

    public void Authorize(AccessContext access) => access.Demand(AccessRight.TriageFindings, Workspace);
}

/// <summary>Allows to send exactly the texts with this hash.</summary>
public sealed record ApprovePublication(string IdempotencyKey, WorkspaceId Workspace, Guid PublicationId, string ContentHash) : ICommand
{
    public static string Name => "publication.approve";

    public string Subject => $"{Workspace}/{PublicationId}";

    public void Authorize(AccessContext access) => access.Demand(AccessRight.Publish, Workspace);
}

/// <summary>Ends a plan without sending anything. Whoever may make a plan may also drop it.</summary>
public sealed record RefusePublication(string IdempotencyKey, WorkspaceId Workspace, Guid PublicationId, string Reason) : ICommand
{
    public static string Name => "publication.refuse";

    public string Subject => $"{Workspace}/{PublicationId}";

    public void Authorize(AccessContext access) => access.Demand(AccessRight.TriageFindings, Workspace);
}

/// <summary>Sends a stopped delivery again. The approval still covers the same text only.</summary>
public sealed record RetryDelivery(string IdempotencyKey, WorkspaceId Workspace, Guid PublicationId, Guid DeliveryId) : ICommand
{
    public static string Name => "publication.retry";

    public string Subject => $"{Workspace}/{PublicationId}/{DeliveryId}";

    public void Authorize(AccessContext access) => access.Demand(AccessRight.Publish, Workspace);
}

public enum IssueAction
{
    Create,
    Update,
    Close,

    /// <summary>It is closed in the tracker, and the finding needs work.</summary>
    Reopen,
}

public sealed record PlannedIssue(Guid FindingId, long FindingVersion, IssueAction Action, IssueContent Issue);

public sealed record SkippedFinding(Guid FindingId, string Reason);

/// <param name="Issues">In the order they are sent.</param>
/// <param name="Skipped">Findings somebody asked for by name and why they are not here.</param>
/// <param name="Remaining">How many more would fit another plan.</param>
public sealed record PublicationContent(IReadOnlyList<PlannedIssue> Issues, IReadOnlyList<SkippedFinding> Skipped, int Remaining);

/// <summary>Plans, approvals and the outbox of issues (ADR-026).</summary>
public sealed class Publications(
    CommandExecutor executor, ISettingsStore settings, IFindingStore findings, IPublicationStore store, IEnumerable<IIssuePublisher> publishers, TimeProvider time)
{
    public const int MaxIssues = 50;

    private static readonly FindingStatus[] AllStatuses = Enum.GetValues<FindingStatus>();
    private static readonly TimeSpan Validity = TimeSpan.FromHours(24);

    public async Task<IReadOnlyList<PublishTargetView>> ListTargetsAsync(AccessContext access, WorkspaceId workspace, CancellationToken ct)
    {
        access.Demand(AccessRight.Read, workspace);
        var current = await settings.FindAsync(workspace, ct) ?? throw new ObjectNotFoundException();
        return
        [
            .. current.PublishTargets.Where(target => target.Repositories.All(id => access.CanSee(workspace, id)))
                .Select(target => new PublishTargetView(target.Id, target.Kind, target.Enabled, Describe(target), target.Repositories, target.MinSeverity, target.Labels)),
        ];
    }

    public Task<PublicationView> PrepareAsync(AccessContext access, PreparePublication command, CancellationToken ct) => executor.ExecuteAsync(
        access,
        command,
        async (request, token) =>
        {
            var target = await FindTargetAsync(access, request.Workspace, request.Target, token);
            if (request.Findings.Count > MaxIssues || request.Findings.Distinct().Count() != request.Findings.Count)
            {
                throw new InvalidCommandException($"Up to {MaxIssues} different findings fit one publication.");
            }

            var destination = Describe(target);
            var content = await PlanAsync(access, request, target, destination, token);
            var now = time.GetUtcNow();
            var publication = new Publication
            {
                Id = Guid.CreateVersion7(),
                Workspace = request.Workspace,
                Target = target.Id,
                Destination = destination,
                Repositories = target.Repositories,
                Content = JsonSerializer.Serialize(content, AuditMeshJson.Options),
                ContentHash = Hash(destination, content),
                CreatedBy = access.Actor,
                CreatedAt = now,
                ExpiresAt = now + Validity,
            };
            await store.AddAsync(publication, token);
            return PublicationView.From(publication, now);
        },
        ct);

    public Task<PublicationView> ApproveAsync(AccessContext access, ApprovePublication command, CancellationToken ct) => executor.ExecuteAsync(
        access,
        command,
        async (request, token) =>
        {
            await store.LockAsync(request.Workspace, token);
            var publication = await FindAsync(access, request.Workspace, request.PublicationId, token);
            var now = time.GetUtcNow();
            if (publication.Status != PublicationStatus.Planned || publication.ExpiresAt <= now)
            {
                throw new InvalidCommandException("Only a new plan can be approved. Prepare another one.");
            }

            if (publication.ContentHash != request.ContentHash)
            {
                throw new InvalidCommandException("The approval is for another content.");
            }

            var content = JsonSerializer.Deserialize<PublicationContent>(publication.Content, AuditMeshJson.Options)!;
            if (content.Issues.Count == 0)
            {
                throw new InvalidCommandException("There is nothing to publish.");
            }

            var target = await FindTargetAsync(access, request.Workspace, publication.Target, token);
            if (!target.Enabled || Describe(target) != publication.Destination || !publication.Repositories.All(target.Repositories.Contains))
            {
                throw new InvalidCommandException("The target is switched off in the settings or has changed after the plan was made.");
            }

            var open = await store.ListOpenDeliveriesAsync(publication.Destination, token);
            if (content.Issues.Any(item => open.Contains(item.FindingId)))
            {
                throw new InvalidCommandException("Another publication of the same findings has not ended yet.");
            }

            // A person approved that new issues appear, so none may have appeared since.
            var known = (await store.ListIssuesAsync(request.Workspace, publication.Destination, token)).Where(static item => !item.Missing).Select(static item => item.FindingId).ToHashSet();
            if (content.Issues.Any(item => item.Action == IssueAction.Create && known.Contains(item.FindingId)))
            {
                throw new InvalidCommandException("One of the findings got an issue after this plan was made. Prepare another one.");
            }

            var approved = publication with { Status = PublicationStatus.Approved, ApprovedBy = access.Actor, ApprovedAt = now };
            Delivery[] deliveries =
            [
                // The ids keep the order of the plan.
                .. content.Issues.Select((item, index) => new Delivery
                {
                    Id = Guid.CreateVersion7(now.AddMilliseconds(index)),
                    PublicationId = publication.Id,
                    Workspace = publication.Workspace,
                    Target = publication.Target,
                    Destination = publication.Destination,
                    FindingId = item.FindingId,
                    FindingVersion = item.FindingVersion,
                    Content = JsonSerializer.Serialize(item.Issue, AuditMeshJson.Options),
                    AvailableAt = now,
                    CreatedAt = now,
                }),
            ];
            await store.ApproveAsync(approved, deliveries, token);
            return PublicationView.From(approved, now);
        },
        ct);

    public Task<PublicationView> RefuseAsync(AccessContext access, RefusePublication command, CancellationToken ct) => executor.ExecuteAsync(
        access,
        command,
        async (request, token) =>
        {
            var reason = PersonReason.Require(request.Reason);
            await store.LockAsync(request.Workspace, token);
            var publication = await FindAsync(access, request.Workspace, request.PublicationId, token);
            var now = time.GetUtcNow();
            if (publication.Status != PublicationStatus.Planned || publication.ExpiresAt <= now)
            {
                throw new InvalidCommandException("Only a plan that waits can be refused.");
            }

            var refused = publication with { Status = PublicationStatus.Refused, RefusedBy = access.Actor, RefusedAt = now, RefusalReason = reason };
            await store.UpdateAsync(refused, token);
            return PublicationView.From(refused, now);
        },
        ct);

    public Task<DeliveryView> RetryAsync(AccessContext access, RetryDelivery command, CancellationToken ct) => executor.ExecuteAsync(
        access,
        command,
        async (request, token) =>
        {
            await store.LockAsync(request.Workspace, token);
            await FindAsync(access, request.Workspace, request.PublicationId, token);
            var delivery = await store.FindDeliveryAsync(request.Workspace, request.DeliveryId, token);
            if (delivery?.PublicationId != request.PublicationId)
            {
                throw new ObjectNotFoundException();
            }

            if (delivery.Status is not (DeliveryStatus.Failed or DeliveryStatus.Blocked))
            {
                throw new InvalidCommandException("Only a failed or a blocked delivery can be repeated.");
            }

            if ((await store.ListOpenDeliveriesAsync(delivery.Destination, token)).Contains(delivery.FindingId))
            {
                throw new InvalidCommandException("Another publication of the same finding has not ended yet.");
            }

            var again = delivery with { Status = DeliveryStatus.Pending, Attempts = 0, AvailableAt = time.GetUtcNow(), Reason = null, FinishedAt = null };
            await store.RetryAsync(again, token);
            return DeliveryView.From(again);
        },
        ct);

    public async Task<Page<PublicationSummary>> ListAsync(AccessContext access, WorkspaceId workspace, Guid? finding, PageRequest page, CancellationToken ct)
    {
        access.Demand(AccessRight.Read, workspace);
        var now = time.GetUtcNow();
        return page.Cut(await store.ListAsync(workspace, access.VisibleRepositories(workspace), finding, page, ct), static item => item.Id.ToString())
            .Select(item => PublicationSummary.From(item, now));
    }

    public async Task<PublicationDetails> GetAsync(AccessContext access, WorkspaceId workspace, Guid id, CancellationToken ct)
    {
        access.Demand(AccessRight.Read, workspace);
        var publication = await FindAsync(access, workspace, id, ct);
        var deliveries = await store.ListDeliveriesAsync(id, ct);
        var links = deliveries.Count == 0 ? [] : (await store.ListIssuesAsync(workspace, publication.Destination, ct)).ToDictionary(static item => item.FindingId, static item => item.Url);
        return new PublicationDetails(
            PublicationView.From(publication, time.GetUtcNow()),
            [.. deliveries.Select(item => DeliveryView.From(item) with { Url = links.GetValueOrDefault(item.FindingId) })]);
    }

    public async Task<IReadOnlyList<IssueLinkView>> ListIssuesAsync(AccessContext access, WorkspaceId workspace, Guid findingId, CancellationToken ct)
    {
        access.Demand(AccessRight.Read, workspace);
        var finding = await findings.FindAsync(workspace, findingId, ct) ?? throw new ObjectNotFoundException();
        access.Demand(AccessRight.Read, workspace, finding.Repositories);
        return [.. (await store.ListIssuesAsync(workspace, findingId, ct)).Select(static item => new IssueLinkView(item.Destination, item.ExternalId, item.Url, item.Closed, item.Missing, item.UpdatedAt, item.CheckedAt))];
    }

    private async Task<PublicationContent> PlanAsync(AccessContext access, PreparePublication request, PublishTargetSettings target, string destination, CancellationToken ct)
    {
        var known = (await store.ListIssuesAsync(request.Workspace, destination, ct)).ToDictionary(static item => item.FindingId);
        var named = request.Findings.Count > 0;
        List<Finding> wanted = [];
        if (named)
        {
            foreach (var id in request.Findings)
            {
                var finding = await findings.FindAsync(request.Workspace, id, ct) ?? throw new ObjectNotFoundException();
                access.Demand(AccessRight.Read, request.Workspace, finding.Repositories);
                wanted.Add(finding);
            }
        }
        else
        {
            wanted.AddRange((await findings.ListAsync(request.Workspace, AllStatuses, ct))
                .Where(item => item.Repositories.All(id => target.Repositories.Contains(id) && access.CanSee(request.Workspace, id)))
                .Where(item => known.ContainsKey(item.Id) || item.Severity >= target.MinSeverity)
                .OrderByDescending(static item => item.Severity).ThenBy(static item => item.Id));
        }

        List<PlannedIssue> issues = [];
        List<SkippedFinding> skipped = [];
        var remaining = 0;
        foreach (var finding in wanted)
        {
            var issue = IssueText.Create(finding, await findings.GetLastDetailsAsync(finding.Id, ct), target.Labels);
            var published = known.GetValueOrDefault(finding.Id) is { Missing: false } link ? link : null;
            var reason = !finding.Repositories.All(target.Repositories.Contains) ? "The target does not cover all its repositories."
                : published is null && issue.Closed ? "It needs no work and has no issue."
                : published?.ContentHash == issue.Hash ? "Nothing has changed since the last publication."
                : null;
            if (reason is not null)
            {
                if (named)
                {
                    skipped.Add(new SkippedFinding(finding.Id, reason));
                }
            }
            else if (issues.Count == MaxIssues)
            {
                remaining++;
            }
            else
            {
                issues.Add(new PlannedIssue(finding.Id, finding.Version, published is null ? IssueAction.Create : issue.Closed ? IssueAction.Close : published.Closed ? IssueAction.Reopen : IssueAction.Update, issue));
            }
        }

        return new PublicationContent(issues, skipped, remaining);
    }

    private async Task<PublishTargetSettings> FindTargetAsync(AccessContext access, WorkspaceId workspace, string id, CancellationToken ct)
    {
        var target = (await settings.FindAsync(workspace, ct))?.PublishTargets.FirstOrDefault(item => item.Id == id) ?? throw new ObjectNotFoundException();
        access.Demand(AccessRight.Read, workspace, target.Repositories);
        return target;
    }

    private async Task<Publication> FindAsync(AccessContext access, WorkspaceId workspace, Guid id, CancellationToken ct)
    {
        var publication = await store.FindAsync(workspace, id, ct) ?? throw new ObjectNotFoundException();
        access.Demand(AccessRight.Read, workspace, publication.Repositories);
        return publication;
    }

    private string Describe(PublishTargetSettings target) => publishers.First(item => item.Kind == target.Kind).Describe(target);

    private static string Hash(string destination, PublicationContent content) =>
        Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new { destination, content }, AuditMeshJson.Options)));
}
