using System.Linq.Expressions;
using Levante.AuditMesh.Application.Queries;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Findings;
using Levante.AuditMesh.Domain.Runs;
using Microsoft.EntityFrameworkCore;

namespace Levante.AuditMesh.Persistence.Postgres;

/// <summary>One place for the filters of lists and counts, so a number and the list behind it cannot differ.</summary>
internal static class AuditFilters
{
    public static IQueryable<AuditRun> FilterRuns(this AuditMeshDbContext database, WorkspaceId workspace, IReadOnlyCollection<RepositoryId>? visible, RunFilter filter) => database.Runs
        .Where(row => row.Workspace == workspace)
        .If(visible is not null, row => row.Repositories.All(id => visible!.Contains(id)))
        .If(filter.Status is not null, row => row.Status == filter.Status)
        .If(filter.Repository is not null, row => row.Repositories.Contains(filter.Repository!.Value))
        .If(filter.Since is not null, row => row.CreatedAt >= filter.Since);

    /// <summary>Audits of a branch. A run over the links alone, a proposed change and a repair say nothing about the state of a repository.</summary>
    public static IQueryable<AuditRun> OfRepositories(this IQueryable<AuditRun> rows) =>
        rows.Where(static row => row.Mode != RunMode.CrossRepository && row.Proposal == null && row.Repair == null);

    /// <summary>Runs whose answers were taken over into the findings. A stopped or failed one ends before that.</summary>
    public static IQueryable<AuditRun> WithResults(this IQueryable<AuditRun> rows) =>
        rows.Where(static row => (row.Status == RunStatus.Succeeded || row.Status == RunStatus.Partial) && row.Proposal == null && row.Repair == null);

    /// <summary>Statements nobody answered: the check has not finished.</summary>
    public static IQueryable<Candidate> Unanswered(this IQueryable<Candidate> rows) =>
        rows.Where(static row => row.Status == CandidateStatus.Pending || (row.Status == CandidateStatus.Inconclusive && row.Verification == null));

    public static IQueryable<Finding> FilterFindings(this AuditMeshDbContext database, WorkspaceId workspace, IReadOnlyCollection<RepositoryId>? visible, FindingFilter filter) => database.Findings
        .Where(row => row.Workspace == workspace)
        .If(visible is not null, row => row.Repositories.All(id => visible!.Contains(id)))
        .If(filter.Statuses is { Count: > 0 }, row => filter.Statuses!.Contains(row.Status))
        .If(filter.Severities is { Count: > 0 }, row => filter.Severities!.Contains(row.Severity))
        .If(filter.Repository is not null, row => row.Repositories.Contains(filter.Repository!.Value))
        .If(filter.Rule is not null, row => row.Rule == filter.Rule)
        .If(filter.Text is not null, row => EF.Functions.ILike(row.Title, Pattern(filter.Text!), "\\") || EF.Functions.ILike(row.Rule, Pattern(filter.Text!), "\\"))
        .If(filter.NewSince is not null, row => row.FirstObservedAt >= filter.NewSince)
        .If(filter.ChangedSince is not null, row => database.FindingEvents.Any(change => change.FindingId == row.Id && change.Version == row.Version && change.At >= filter.ChangedSince))
        .If(filter.Run is not null, row => database.FindingOccurrences.Any(seen => seen.RunId == filter.Run && seen.FindingId == row.Id));

    public static IQueryable<T> If<T>(this IQueryable<T> rows, bool condition, Expression<Func<T, bool>> filter) => condition ? rows.Where(filter) : rows;

    /// <summary>The text of a person is never a pattern.</summary>
    private static string Pattern(string text) => $"%{text.Replace(@"\", @"\\", StringComparison.Ordinal).Replace("%", @"\%", StringComparison.Ordinal).Replace("_", @"\_", StringComparison.Ordinal)}%";
}
