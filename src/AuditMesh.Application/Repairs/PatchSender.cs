using System.Text.Json;
using Levante.AuditMesh.Application.Access;
using Levante.AuditMesh.Application.Agents;
using Levante.AuditMesh.Application.Artifacts;
using Levante.AuditMesh.Application.Findings;
using Levante.AuditMesh.Application.Publishing;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Application.Sources;
using Levante.AuditMesh.Domain.Findings;
using Levante.AuditMesh.Domain.Repairs;

namespace Levante.AuditMesh.Application.Repairs;

/// <summary>
/// Publishes one approved patch or withdraws a published one. Everything the approval was given for is checked again: the settings, the
/// finding, the hash of the patch, the contents it changes and, by the publisher, the commit of the branch.
/// </summary>
public sealed class PatchSender(
    IPatchStore store, ISettingsStore settings, IFindingStore findings, ISourceStore sources, ArtifactService storage, IEnumerable<IPatchPublisher> publishers, TimeProvider time)
{
    /// <returns>Null: there was nothing to do.</returns>
    public async Task<Patch?> SendNextAsync(CancellationToken ct)
    {
        if (await store.ClaimAsync(OutboxPolicy.Lease, ct) is not { } patch)
        {
            return null;
        }

        var result = await SendAsync(patch, ct);
        return await store.FinishAsync(result, ct) ? result : patch;
    }

    private async Task<Patch> SendAsync(Patch patch, CancellationToken ct)
    {
        var repository = (await settings.FindAsync(patch.Workspace, ct))?.Repositories.FirstOrDefault(item => item.Id == patch.Repository);
        var target = repository?.Repair?.Publish;
        var publisher = target is null ? null : publishers.FirstOrDefault(item => item.Kind == target.Kind);
        if (target is null || publisher is null || publisher.Describe(target) != patch.Destination)
        {
            return End(PatchStatus.Blocked, "Publishing is switched off in the settings, or the project is another one than at the approval.");
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(OutboxPolicy.Timeout);
        try
        {
            return patch.Status == PatchStatus.Withdrawing
                ? await WithdrawAsync(repository!, target, publisher, timeout.Token)
                : await PublishAsync(repository!, target, publisher, timeout.Token);
        }
        catch (PublishException exception)
        {
            return exception.Failure switch
            {
                // Waiting is not a failure. The attempt is given back.
                PublishFailure.Limited => Later(exception.Message, exception.RetryAfter ?? OutboxPolicy.Backoff(patch.Attempts)) with { Attempts = patch.Attempts - 1 },
                PublishFailure.Outdated => End(PatchStatus.Outdated, exception.Message),
                PublishFailure.Unavailable => Again(exception.Message),
                _ => End(PatchStatus.Blocked, exception.Message),
            };
        }
        catch (Exception exception) when (exception is ExpiredArtifactException or DamagedArtifactException or ObjectNotFoundException or MalformedAnswerException)
        {
            return End(PatchStatus.Outdated, "The approved patch does not exist any more, or it does not fit the commit.");
        }
        catch (SourceException exception)
        {
            return exception.Retryable ? Again(exception.Message) : End(PatchStatus.Blocked, exception.Message);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return Again("The server did not answer in time.");
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // The type is enough: a text could repeat an address or an answer.
            return Again($"Unexpected error: {exception.GetType().Name}.");
        }

        async Task<Patch> PublishAsync(RepositorySettings repository, RepairPublishSettings target, IPatchPublisher publisher, CancellationToken token)
        {
            var finding = await findings.FindAsync(patch.Workspace, patch.FindingId, token);
            if (finding?.Version != patch.FindingVersion || finding.Status is not (FindingStatus.Open or FindingStatus.Regressed))
            {
                return End(PatchStatus.Outdated, "The finding has changed after the approval.");
            }

            var file = JsonSerializer.Deserialize<PatchFile>(
                (await storage.ReadAsync(RepairHandler.AccessTo(patch), patch.Workspace, patch.ContentHash!, token)).Bytes, AuditMeshJson.Options)!;
            var before = await RepairHandler.ReadAsync(sources, patch, repository, file.Files.Select(static item => item.Path), token);
            var changes = PatchBuilder.Build(file.Edits, before, repository.Tests?.Directory);
            if (file.PatchId != patch.Id || file.Commit != patch.Commit || file.Destination != patch.Destination || file.Check != PatchCheck.Repaired
                || !changes.Select(static item => new PatchFile.Change(item.Path, item.BeforeId, item.AfterId)).SequenceEqual(file.Files))
            {
                return End(PatchStatus.Outdated, "The approved patch does not fit the commit.");
            }

            var published = await publisher.PublishAsync(
                target,
                new PatchContent(repository.Branch, patch.Commit, patch.Branch, PatchText.Message(file), PatchText.Title(file), PatchText.Body(file, patch.ApprovedBy!), changes),
                token);
            return End(PatchStatus.Published, null) with { ExternalId = published.Id, Url = published.Url, PublishedCommit = published.Commit };
        }

        async Task<Patch> WithdrawAsync(RepositorySettings repository, RepairPublishSettings target, IPatchPublisher publisher, CancellationToken token) =>
            await publisher.WithdrawAsync(target, repository.Branch, patch.Branch, patch.PublishedCommit, token) switch
            {
                PatchRemoval.Merged => End(PatchStatus.Published, "It is merged already. Only the people of the repository can revert it."),
                PatchRemoval.BranchKept => End(PatchStatus.Withdrawn, "The request is closed. The branch has other commits, so it stays."),
                _ => End(PatchStatus.Withdrawn, null),
            };

        Patch End(PatchStatus status, string? reason) => patch with { Status = status, Reason = reason, LeaseExpiresAt = null };

        Patch Later(string reason, TimeSpan pause) => patch with { Reason = reason, LeaseExpiresAt = null, AvailableAt = time.GetUtcNow() + OutboxPolicy.Limit(pause) };

        Patch Again(string reason) => patch.Attempts >= OutboxPolicy.MaxAttempts ? End(PatchStatus.Blocked, reason) : Later(reason, OutboxPolicy.Backoff(patch.Attempts));
    }
}
