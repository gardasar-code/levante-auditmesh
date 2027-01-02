using System.ComponentModel;
using Levante.AuditMesh.Application.Access;
using Levante.AuditMesh.Application.Commands;
using Levante.AuditMesh.Application.Queries;
using Levante.AuditMesh.Domain;
using Microsoft.AspNetCore.Mvc;
using static Levante.AuditMesh.Host.Api.AuditEndpoints;

namespace Levante.AuditMesh.Host.Api;

/// <summary>Requests of clients that wait for a person. There is no tool of MCP for them on purpose.</summary>
internal static class ApprovalEndpoints
{
    public static void Map(RouteGroupBuilder workspace)
    {
        var approvals = workspace.MapGroup("/approvals").WithTags("Approvals");
        approvals.MapGet("/", static (
                WorkspaceId workspace, [Description("Only those that can still be decided.")] bool? waiting, [Description(CursorText)] string? cursor,
                [Description(LimitText)] int? limit, AccessContext access, Approvals requests, CancellationToken ct) =>
                requests.ListAsync(access, workspace, waiting ?? false, PageRequest.Create(cursor, limit), ct))
            .WithName("listApprovals").WithSummary("The newest first. For callers with the whole workspace.");
        approvals.MapPost("/{approval:guid}/decision", static (
                WorkspaceId workspace, Guid approval, DecideApprovalRequest request, [FromHeader(Name = KeyHeader), Description(KeyText)] string key,
                AccessContext access, Approvals requests, CancellationToken ct) =>
                requests.DecideAsync(access, new DecideApproval(key, workspace, approval, request.Approved, request.Reason), ct))
            .WithName("decideApproval").WithSummary("Allows one request once, or refuses it. Whoever asked cannot decide.").ProducesConflicts();
    }
}
