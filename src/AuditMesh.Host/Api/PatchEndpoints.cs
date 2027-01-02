using System.ComponentModel;
using Levante.AuditMesh.Application.Access;
using Levante.AuditMesh.Application.Repairs;
using Levante.AuditMesh.Domain;
using Microsoft.AspNetCore.Mvc;
using static Levante.AuditMesh.Host.Api.AuditEndpoints;

namespace Levante.AuditMesh.Host.Api;

/// <summary>Repairs: a request, a patch to read, an approval, a withdrawal. There is nothing here that merges.</summary>
internal static class PatchEndpoints
{
    public static void Map(RouteGroupBuilder workspace)
    {
        workspace.MapGet("/findings/{id:guid}/patches", static (WorkspaceId workspace, Guid id, AccessContext access, Patches commands, CancellationToken ct) =>
                commands.ListAsync(access, workspace, id, ct))
            .WithName("listPatches").WithTags("Repairs").WithSummary("Repairs of the finding, and whether another one can be asked for.");
        workspace.MapPost("/findings/{id:guid}/patches", static (
                WorkspaceId workspace, Guid id, RequestPatchRequest request, [FromHeader(Name = KeyHeader), Description(KeyText)] string key,
                AccessContext access, Patches commands, CancellationToken ct) =>
                commands.RequestAsync(access, new RequestPatch(key, workspace, id, request.Commit), ct))
            .WithName("requestPatch").WithTags("Repairs").WithSummary("Asks an agent for a repair and tests it. Nothing leaves the installation.")
            .ProducesProblem(StatusCodes.Status429TooManyRequests).ProducesConflicts();

        var patches = workspace.MapGroup("/patches/{patch:guid}").WithTags("Repairs");
        patches.MapGet("/", static (WorkspaceId workspace, Guid patch, AccessContext access, Patches commands, CancellationToken ct) => commands.GetAsync(access, workspace, patch, ct))
            .WithName("getPatch").WithSummary("The patch as a diff.").ProducesProblem(StatusCodes.Status410Gone);
        patches.MapPost("/approve", static (
                WorkspaceId workspace, Guid patch, ApprovePatchRequest request, [FromHeader(Name = KeyHeader), Description(KeyText)] string key,
                AccessContext access, Patches commands, CancellationToken ct) =>
                commands.ApproveAsync(access, new ApprovePatch(key, workspace, patch, request.ContentHash), ct))
            .WithName("approvePatch").WithSummary("Allows to publish exactly this patch as a branch with a draft request. For administrators.").ProducesConflicts();
        patches.MapPost("/withdraw", static (
                WorkspaceId workspace, Guid patch, [FromBody] WithdrawPatchRequest? request, [FromHeader(Name = KeyHeader), Description(KeyText)] string key,
                AccessContext access, Patches commands, CancellationToken ct) =>
                commands.WithdrawAsync(access, new WithdrawPatch(key, workspace, patch, request?.Reason), ct))
            .WithName("withdrawPatch").WithSummary("Refuses the patch, or closes its request and removes its branch. For administrators.").ProducesConflicts();
        patches.MapPost("/retry", static (
                WorkspaceId workspace, Guid patch, [FromHeader(Name = KeyHeader), Description(KeyText)] string key, AccessContext access, Patches commands, CancellationToken ct) =>
                commands.RetryAsync(access, new RetryPatch(key, workspace, patch), ct))
            .WithName("retryPatch").WithSummary("Continues with a blocked patch.").ProducesConflicts();
    }
}
