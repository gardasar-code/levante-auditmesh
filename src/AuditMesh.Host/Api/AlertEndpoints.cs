using System.ComponentModel;
using Levante.AuditMesh.Application.Access;
using Levante.AuditMesh.Application.Alerts;
using Levante.AuditMesh.Application.Queries;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Alerts;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using static Levante.AuditMesh.Host.Api.AuditEndpoints;

namespace Levante.AuditMesh.Host.Api;

/// <summary>Results of static analysis tools. A CI uploads them, nothing is fetched.</summary>
internal static class AlertEndpoints
{
    public static void Map(RouteGroupBuilder workspace)
    {
        var alerts = workspace.MapGroup("/alerts").WithTags("Alerts");
        alerts.MapGet("/", static (
                WorkspaceId workspace, [Description(CursorText)] string? cursor, [Description(LimitText)] int? limit, AccessContext access, AlertImports imports, CancellationToken ct) =>
                imports.ListAsync(access, workspace, PageRequest.Create(cursor, limit), ct))
            .WithName("listAlertImports").WithSummary("Uploaded results of tools, refused ones included, the newest first.");
        alerts.MapPost("/", ImportAsync)
            .WithName("importAlerts").WithSummary("Takes a SARIF 2.1.0 file of an approved tool. The next audit gives its alerts to the agents as hints.")
            .Accepts<Dictionary<string, object>>("application/sarif+json", "application/json").WithMetadata(new RequestSizeLimitAttribute(AlertImports.MaxBytes))
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge).ProducesConflicts();
    }

    /// <summary>A refused file is an answer of its own: the pipeline that has sent it has to notice.</summary>
    private static async Task<Results<Ok<AlertImportResult>, UnprocessableEntity<AlertImportResult>, ProblemHttpResult>> ImportAsync(
        WorkspaceId workspace,
        [Description("Id of the source in the settings.")] string source,
        RepositoryId repository,
        [Description("The commit the tool has looked at.")] CommitSha commit,
        [Description("Directory of the checkout, when the tool writes absolute paths.")] string? root,
        [FromHeader(Name = KeyHeader), Description(KeyText)] string key,
        HttpRequest request,
        AccessContext access,
        AlertImports imports,
        CancellationToken ct)
    {
        if (await BoundedBody.ReadAsync(request.Body, AlertImports.MaxBytes, ct) is not { } content)
        {
            return TypedResults.Problem($"The file is larger than {AlertImports.MaxBytes / 1024 / 1024} MB.", statusCode: StatusCodes.Status413PayloadTooLarge);
        }

        var result = await imports.ImportAsync(
            access, new ImportAlerts { IdempotencyKey = key, Workspace = workspace, Source = source, Repository = repository, Commit = commit, Root = root, ContentHash = string.Empty }, content, ct);
        return result.Imports.All(static item => item.Status == AlertImportStatus.Accepted) ? TypedResults.Ok(result) : TypedResults.UnprocessableEntity(result);
    }
}
