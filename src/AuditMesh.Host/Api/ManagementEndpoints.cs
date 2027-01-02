using System.ComponentModel;
using Levante.AuditMesh.Application.Access;
using Levante.AuditMesh.Application.Agents;
using Levante.AuditMesh.Application.Commands;
using Levante.AuditMesh.Application.Context;
using Levante.AuditMesh.Application.Queries;
using Levante.AuditMesh.Application.Runs;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Host.Access;
using Levante.AuditMesh.Host.Mcp;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using static Levante.AuditMesh.Host.Api.AuditEndpoints;

namespace Levante.AuditMesh.Host.Api;

/// <summary>What an operator and an administrator look after: schedules, agents, connections, the state of the system.</summary>
internal static class ManagementEndpoints
{
    public static void MapInstallation(RouteGroupBuilder api)
    {
        api.MapPost("/providers/{provider}/update", static async Task<Accepted<ProviderRequest>> (
                string provider, UpdateProviderRequest request, [FromHeader(Name = KeyHeader), Description(KeyText)] string key,
                AccessContext access, ProviderCommands commands, CancellationToken ct) =>
                TypedResults.Accepted((string?)null, await commands.UpdateAsync(access, new UpdateProvider(key, provider, request.Version), ct)))
            .WithName("updateProvider").WithTags("System").WithSummary("Asks the executor for another version of an agent. The list of providers shows the result.").ProducesConflicts();
        api.MapPost("/providers/{provider}/rollback", static (
                string provider, [FromHeader(Name = KeyHeader), Description(KeyText)] string key, AccessContext access, ProviderCommands commands, CancellationToken ct) =>
                commands.RollBackAsync(access, new RollBackProvider(key, provider), ct))
            .WithName("rollBackProvider").WithTags("System").WithSummary("Returns to the version before.").ProducesConflicts();

        var system = api.MapGroup("/system").WithTags("System");
        system.MapGet("/state", static (AccessContext access, SystemQueries queries, CancellationToken ct) => queries.GetAsync(access, ct))
            .WithName("getSystemState").WithSummary("Database, queue, scheduler and storage in numbers, and when something needed a person. For operators.");
        system.MapGet("/access", static (AccessContext access, IOptionsMonitor<AccessOptions> options, McpOptions mcp) => AccessView.Create(access, options.CurrentValue, mcp))
            .WithName("getAccess").WithSummary("Who has access to the workspaces of the caller. For administrators.");
        system.MapGet("/audit-trail", static (
                [Description("A part of the name.")] string? actor, [Description("For example run.start.")] string? command, Choice<AccessChannel>? channel, Choice<AuditOutcome>? outcome,
                [Description("Not before this moment.")] DateTimeOffset? from, [Description("Before this moment.")] DateTimeOffset? to,
                [Description(CursorText)] string? cursor, [Description(LimitText)] int? limit, AccessContext access, SystemQueries queries, CancellationToken ct) =>
                queries.ListTrailAsync(access, new TrailFilter(actor, command, channel?.Value, outcome?.Value, from, to), PageRequest.Create(cursor, limit), ct))
            .WithName("listAuditTrail").WithSummary("Accepted and refused commands, the newest first. For administrators.");
    }

    public static void MapWorkspace(RouteGroupBuilder workspace)
    {
        var schedules = workspace.MapGroup("/schedules").WithTags("Schedules");
        schedules.MapGet("/", static (WorkspaceId workspace, AccessContext access, AuditQueries queries, CancellationToken ct) => queries.ListSchedulesAsync(access, workspace, ct))
            .WithName("listSchedules").WithSummary("With the next moments and the last audit.");
        schedules.MapGet("/preview", static (
                WorkspaceId workspace, string cron, string timeZone, AccessContext access, ScheduleCommands commands) =>
            {
                access.Demand(Domain.Access.AccessRight.Read, workspace);
                return commands.Preview(cron, timeZone, PreviewMoments);
            })
            .WithName("previewSchedule").WithSummary("The next moments of an expression. Nothing is saved.");
        schedules.MapPut("/{schedule}", static (
                WorkspaceId workspace, string schedule, SaveScheduleRequest request, [FromHeader(Name = KeyHeader), Description(KeyText)] string key,
                AccessContext access, ScheduleCommands commands, CancellationToken ct) =>
                commands.SaveAsync(
                    access,
                    new SaveSchedule
                    {
                        IdempotencyKey = key,
                        Workspace = workspace,
                        ScheduleId = schedule,
                        Mode = request.Mode,
                        Cron = request.Cron,
                        TimeZone = request.TimeZone,
                        Group = request.Group,
                        Repositories = request.Repositories,
                        ExpectedVersion = request.ExpectedVersion,
                    },
                    ct))
            .WithName("saveSchedule").WithSummary("Schedules of the settings file cannot be changed here.").ProducesConflicts();
        schedules.MapDelete("/{schedule}", static (
                WorkspaceId workspace, string schedule, long expectedVersion, [FromHeader(Name = KeyHeader), Description(KeyText)] string key,
                AccessContext access, ScheduleCommands commands, CancellationToken ct) =>
                commands.DeleteAsync(access, new DeleteSchedule(key, workspace, schedule, expectedVersion), ct))
            .WithName("deleteSchedule").ProducesConflicts();

        var connections = workspace.MapGroup("/connections").WithTags("Connections");
        connections.MapGet("/", static (WorkspaceId workspace, AccessContext access, Connections commands, CancellationToken ct) => commands.ListAsync(access, workspace, ct))
            .WithName("listConnections").WithSummary("External MCP servers and what is approved. For administrators.");
        connections.MapPost("/{server}/suspend", static (
                WorkspaceId workspace, string server, SuspendConnectionRequest request, [FromHeader(Name = KeyHeader), Description(KeyText)] string key,
                AccessContext access, Connections commands, CancellationToken ct) =>
                commands.SuspendAsync(access, new SuspendConnection(key, workspace, server, request.Suspended, request.ExpectedVersion), ct))
            .WithName("suspendConnection").WithSummary("Works at once, also for running audits. It cannot give more than the settings approve.").ProducesConflicts();
        connections.MapPost("/{server}/probe", static (
                WorkspaceId workspace, string server, [FromHeader(Name = KeyHeader), Description(KeyText)] string key, AccessContext access, Connections commands, CancellationToken ct) =>
                commands.ProbeAsync(access, new ProbeConnection(key, workspace, server), ct))
            .WithName("probeConnection").WithSummary("Asks the server what it offers and compares it with what is approved.").ProducesConflicts();
    }

    private const int PreviewMoments = 5;
}
