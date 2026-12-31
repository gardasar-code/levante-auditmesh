using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using Levante.AuditMesh.Application.Queries;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Access;
using Levante.AuditMesh.Domain.Findings;
using Levante.AuditMesh.Domain.Publishing;
using Levante.AuditMesh.Domain.Runs;

namespace Levante.AuditMesh.Application.Notifications;

/// <summary>Address of the portal for the links in messages. Null: messages have no links.</summary>
public sealed record PortalAddress(string? Url);

/// <summary>
/// The bodies of messages, version 1. Only ids, states and numbers of our own: no titles, paths, commits, reasons or names of
/// people. A chat has other readers than the portal.
/// </summary>
public static class NotificationText
{
    /// <summary>The body is JSON and never a part of a page, so letters stay readable.</summary>
    private static readonly JsonSerializerOptions Format = new(AuditMeshJson.Options) { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static string Finished(AuditRun run, IReadOnlyList<RunFinding> changes, IReadOnlyDictionary<CandidateStatus, int> candidates, string? portal)
    {
        var url = Link(portal, $"/w/{run.Workspace}/runs/{run.Id}");
        var state = run.Status == RunStatus.Succeeded ? "finished" : "finished with gaps";
        if (run.Proposal is { } proposal)
        {
            var confirmed = candidates.GetValueOrDefault(CandidateStatus.Confirmed);
            return Write("audit.finished", new { run.Workspace, RunId = run.Id, run.Status, run.Repositories, run.Proposal, Confirmed = confirmed, Url = url },
                string.Create(CultureInfo.InvariantCulture, $"Audit of the proposed change {proposal} in {Names(run)} {state}: {confirmed} confirmed."), url);
        }

        var fresh = Count(static change => change.Version == 1);
        var regressed = Count(static change => change.Status == FindingStatus.Regressed);
        var resolved = Count(static change => change.Status == FindingStatus.Resolved);
        var severe = changes.Count(static item => item.Event is { Status: FindingStatus.Open or FindingStatus.Regressed } && item.Finding.Severity >= Severity.High);
        return Write("audit.finished",
            new { run.Workspace, RunId = run.Id, run.Status, run.Repositories, run.Trigger, Findings = new { New = fresh, Regressed = regressed, Resolved = resolved, NewHighOrCritical = severe }, Url = url },
            string.Create(CultureInfo.InvariantCulture, $"Audit of {Names(run)} {state}: {fresh} new, {regressed} came back, {resolved} resolved. High or critical among the new ones: {severe}."), url);

        int Count(Func<FindingEvent, bool> fits) => changes.Count(item => item.Event is { } change && fits(change));
    }

    public static string Stuck(AuditRun run, string? portal)
    {
        var url = Link(portal, $"/w/{run.Workspace}/runs/{run.Id}");
        return Write("audit.stuck", new { run.Workspace, RunId = run.Id, run.Status, run.Repositories, run.Proposal, Url = url },
            $"Audit of {Names(run)} {(run.Status == RunStatus.Failed ? "failed" : "needs an operator")}. Its page says why.", url);
    }

    public static string Waiting(ApprovalRequest request, string? portal)
    {
        var url = Link(portal, $"/w/{request.Workspace}/approvals");
        return Write("approval.waiting", new { request.Workspace, ApprovalId = request.Id, request.Command, request.ExpiresAt, Url = url },
            $"A client asks for the command {request.Command} in {request.Workspace}. A person has to decide.", url);
    }

    public static string Undelivered(Delivery delivery) => Write(
        "delivery.stuck", new { delivery.Workspace, delivery.PublicationId, DeliveryId = delivery.Id, delivery.Target, delivery.Status },
        $"An approved issue could not be written to {delivery.Target} in {delivery.Workspace}.", url: null);

    private static string Write(string type, object data, string text, string? url) => JsonSerializer.Serialize(
        new { SchemaVersion = 1, Type = type, Text = url is null ? text : $"{text} {url}", Data = data }, Format);

    private static string? Link(string? portal, string path) => portal is null ? null : portal.TrimEnd('/') + path;

    private static string Names(AuditRun run) => run.Repositories.Count <= 3
        ? string.Join(", ", run.Repositories.Select(static id => id.Value))
        : string.Create(CultureInfo.InvariantCulture, $"{run.Repositories.Count} repositories of {run.Workspace}");
}
