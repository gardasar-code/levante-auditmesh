using System.Text.Json;
using Levante.AuditMesh.Application.Commands;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Findings;
using Levante.AuditMesh.Domain.Publishing;

namespace Levante.AuditMesh.Application.Publishing;

/// <param name="Id">Id in the settings.</param>
/// <param name="Kind">Kind of the tracker.</param>
/// <param name="Enabled">Plans for it can be approved.</param>
/// <param name="Destination">The place in the tracker.</param>
/// <param name="Repositories">Only findings of these repositories go there.</param>
/// <param name="MinSeverity">What is less severe has to be named.</param>
/// <param name="Labels">Labels every issue gets.</param>
public sealed record PublishTargetView(
    string Id, PublishKind Kind, bool Enabled, string Destination, IReadOnlyList<RepositoryId> Repositories, Severity MinSeverity, IReadOnlyList<string> Labels);

public enum PublicationState
{
    /// <summary>A dry run that can be approved.</summary>
    Planned,

    /// <summary>Nobody approved it in time.</summary>
    Expired,
    Approved,

    /// <summary>A person decided that it is not sent.</summary>
    Refused,

    /// <summary>There was nothing to publish, so it waits for nobody.</summary>
    Empty,
}

public sealed record PublicationSummary(
    Guid Id, string Target, string Destination, PublicationState State, int Issues, string CreatedBy, DateTimeOffset CreatedAt, string? ApprovedBy, DateTimeOffset? ApprovedAt)
{
    public static PublicationSummary From(Publication row, DateTimeOffset now) => new(
        row.Id, row.Target, row.Destination, StateOf(row, now), IssuesOf(row), row.CreatedBy, row.CreatedAt, row.ApprovedBy, row.ApprovedAt);

    internal static PublicationState StateOf(Publication row, DateTimeOffset now) =>
        row.Status switch
        {
            PublicationStatus.Approved => PublicationState.Approved,
            PublicationStatus.Refused => PublicationState.Refused,
            _ when IssuesOf(row) == 0 => PublicationState.Empty,
            _ => row.ExpiresAt <= now ? PublicationState.Expired : PublicationState.Planned,
        };

    private static int IssuesOf(Publication row) => JsonSerializer.Deserialize<PublicationContent>(row.Content, AuditMeshJson.Options)!.Issues.Count;
}

/// <summary>A plan with every text as it would be sent.</summary>
public sealed record PublicationView : ICommandResult
{
    public required Guid Id { get; init; }

    Guid ICommandResult.Reference => Id;

    public required string Target { get; init; }

    public required string Destination { get; init; }

    public required PublicationState State { get; init; }

    /// <summary>Has to be sent back with the approval.</summary>
    public required string ContentHash { get; init; }

    public required IReadOnlyList<PlannedIssue> Issues { get; init; }

    /// <summary>Findings that were asked for by name and are not planned.</summary>
    public required IReadOnlyList<SkippedFinding> Skipped { get; init; }

    /// <summary>How many more findings wait for the next plan.</summary>
    public required int Remaining { get; init; }

    public required string CreatedBy { get; init; }

    public required DateTimeOffset CreatedAt { get; init; }

    public required DateTimeOffset ExpiresAt { get; init; }

    public required string? ApprovedBy { get; init; }

    public required DateTimeOffset? ApprovedAt { get; init; }

    public string? RefusedBy { get; init; }

    public DateTimeOffset? RefusedAt { get; init; }

    public string? RefusalReason { get; init; }

    public static PublicationView From(Publication row, DateTimeOffset now)
    {
        var content = JsonSerializer.Deserialize<PublicationContent>(row.Content, AuditMeshJson.Options)!;
        return new PublicationView
        {
            Id = row.Id,
            Target = row.Target,
            Destination = row.Destination,
            State = PublicationSummary.StateOf(row, now),
            ContentHash = row.ContentHash,
            Issues = content.Issues,
            Skipped = content.Skipped,
            Remaining = content.Remaining,
            CreatedBy = row.CreatedBy,
            CreatedAt = row.CreatedAt,
            ExpiresAt = row.ExpiresAt,
            ApprovedBy = row.ApprovedBy,
            ApprovedAt = row.ApprovedAt,
            RefusedBy = row.RefusedBy,
            RefusedAt = row.RefusedAt,
            RefusalReason = row.RefusalReason,
        };
    }
}

/// <param name="Id">Needed to repeat it.</param>
/// <param name="FindingId">The finding.</param>
/// <param name="Status">Where it is.</param>
/// <param name="Attempts">Since the approval or the last repetition by a person.</param>
/// <param name="AvailableAt">Not tried before.</param>
/// <param name="Reason">Why it is not sent.</param>
/// <param name="FinishedAt">When it ended.</param>
/// <param name="Url">The issue of the finding in the tracker, for people. Null: there is none yet.</param>
public sealed record DeliveryView(
    Guid Id, Guid FindingId, DeliveryStatus Status, int Attempts, DateTimeOffset AvailableAt, string? Reason, DateTimeOffset? FinishedAt, string? Url = null)
{
    public static DeliveryView From(Delivery row) => new(row.Id, row.FindingId, row.Status, row.Attempts, row.AvailableAt, row.Reason, row.FinishedAt);
}

public sealed record PublicationDetails(PublicationView Publication, IReadOnlyList<DeliveryView> Deliveries);

/// <param name="Destination">The place in the tracker.</param>
/// <param name="ExternalId">Number there.</param>
/// <param name="Url">For people.</param>
/// <param name="Closed">State in the tracker when it was seen last.</param>
/// <param name="Missing">Somebody removed it from the tracker.</param>
/// <param name="UpdatedAt">When it was written last.</param>
/// <param name="CheckedAt">When its state was read last.</param>
public sealed record IssueLinkView(string Destination, string ExternalId, string Url, bool Closed, bool Missing, DateTimeOffset UpdatedAt, DateTimeOffset? CheckedAt);
