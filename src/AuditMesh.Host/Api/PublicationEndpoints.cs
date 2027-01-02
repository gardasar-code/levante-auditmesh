using System.ComponentModel;
using Levante.AuditMesh.Application.Access;
using Levante.AuditMesh.Application.Notifications;
using Levante.AuditMesh.Application.Publishing;
using Levante.AuditMesh.Application.Queries;
using Levante.AuditMesh.Domain;
using Microsoft.AspNetCore.Mvc;
using static Levante.AuditMesh.Host.Api.AuditEndpoints;

namespace Levante.AuditMesh.Host.Api;

/// <summary>Issues in a tracker: a plan, an approval, the state of the deliveries.</summary>
internal static class PublicationEndpoints
{
    public static void Map(RouteGroupBuilder workspace)
    {
        workspace.MapGet("/publish-targets", static (WorkspaceId workspace, AccessContext access, Publications commands, CancellationToken ct) =>
                commands.ListTargetsAsync(access, workspace, ct))
            .WithName("listPublishTargets").WithTags("Publications").WithSummary("Issue trackers of the settings.");
        workspace.MapGet("/findings/{id:guid}/issues", static (WorkspaceId workspace, Guid id, AccessContext access, Publications commands, CancellationToken ct) =>
                commands.ListIssuesAsync(access, workspace, id, ct))
            .WithName("listIssues").WithTags("Findings").WithSummary("Issues of the finding in trackers.");

        workspace.MapGet("/notifications", static (
                WorkspaceId workspace, [Description(CursorText)] string? cursor, [Description(LimitText)] int? limit, AccessContext access, NotificationSender messages, CancellationToken ct) =>
                messages.ListAsync(access, workspace, PageRequest.Create(cursor, limit), ct))
            .WithName("listNotifications").WithTags("Publications").WithSummary("Messages to other systems, the newest first. For callers with the whole workspace.");

        var publications = workspace.MapGroup("/publications").WithTags("Publications");
        publications.MapGet("/", static (
                WorkspaceId workspace, [Description("Only plans with an issue for this finding.")] Guid? finding, [Description(CursorText)] string? cursor, [Description(LimitText)] int? limit,
                AccessContext access, Publications commands, CancellationToken ct) =>
                commands.ListAsync(access, workspace, finding, PageRequest.Create(cursor, limit), ct))
            .WithName("listPublications").WithSummary("The newest first.");
        publications.MapPost("/", static (
                WorkspaceId workspace, PreparePublicationRequest request, [FromHeader(Name = KeyHeader), Description(KeyText)] string key,
                AccessContext access, Publications commands, CancellationToken ct) =>
                commands.PrepareAsync(access, new PreparePublication(key, workspace, request.Target, request.Findings), ct))
            .WithName("preparePublication").WithSummary("A dry run: shows every text as it would be sent. Nothing leaves the installation.").ProducesConflicts();
        publications.MapGet("/{publication:guid}", static (WorkspaceId workspace, Guid publication, AccessContext access, Publications commands, CancellationToken ct) =>
                commands.GetAsync(access, workspace, publication, ct))
            .WithName("getPublication");
        publications.MapPost("/{publication:guid}/approve", static (
                WorkspaceId workspace, Guid publication, ApprovePublicationRequest request, [FromHeader(Name = KeyHeader), Description(KeyText)] string key,
                AccessContext access, Publications commands, CancellationToken ct) =>
                commands.ApproveAsync(access, new ApprovePublication(key, workspace, publication, request.ContentHash), ct))
            .WithName("approvePublication").WithSummary("Allows to send exactly these texts. For administrators.").ProducesConflicts();
        publications.MapPost("/{publication:guid}/refuse", static (
                WorkspaceId workspace, Guid publication, RefusePublicationRequest request, [FromHeader(Name = KeyHeader), Description(KeyText)] string key,
                AccessContext access, Publications commands, CancellationToken ct) =>
                commands.RefuseAsync(access, new RefusePublication(key, workspace, publication, request.Reason), ct))
            .WithName("refusePublication").WithSummary("Ends a plan without sending anything.").ProducesConflicts();
        publications.MapPost("/{publication:guid}/deliveries/{delivery:guid}/retry", static (
                WorkspaceId workspace, Guid publication, Guid delivery, [FromHeader(Name = KeyHeader), Description(KeyText)] string key,
                AccessContext access, Publications commands, CancellationToken ct) =>
                commands.RetryAsync(access, new RetryDelivery(key, workspace, publication, delivery), ct))
            .WithName("retryDelivery").WithSummary("Sends a failed or blocked issue again.").ProducesConflicts();
    }
}
