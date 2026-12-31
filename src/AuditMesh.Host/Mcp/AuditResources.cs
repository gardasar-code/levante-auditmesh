using System.ComponentModel;
using System.Text;
using System.Text.Json;
using Levante.AuditMesh.Application;
using Levante.AuditMesh.Application.Access;
using Levante.AuditMesh.Application.Queries;
using Levante.AuditMesh.Application.Reports;
using Levante.AuditMesh.Domain.Runs;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using static Levante.AuditMesh.Host.Mcp.McpArguments;

namespace Levante.AuditMesh.Host.Mcp;

/// <summary>Objects by a logical address. It names ids only, never a file or another server, and every read checks the rights again.</summary>
[McpServerResourceType]
internal sealed class AuditResources
{
    private AuditResources()
    {
    }

    private const string Json = "application/json";
    private const string Workspaces = "auditmesh://workspaces/{workspace}";
    private const string Runs = Workspaces + "/runs/{run}";
    private const string Findings = Workspaces + "/findings/{finding}";

    [McpServerResource(UriTemplate = Workspaces, Name = "workspace", MimeType = Json), Description("Repositories, groups and schedules.")]
    public static async Task<ResourceContents> GetWorkspaceAsync(AccessContext access, AuditQueries queries, string workspace, CancellationToken ct) =>
        ToJson($"auditmesh://workspaces/{workspace}", await queries.GetWorkspaceAsync(access, Workspace(workspace), ct));

    [McpServerResource(UriTemplate = Workspaces + "/overview", Name = "overview", MimeType = Json), Description("The state of a workspace in numbers, for 30 days.")]
    public static async Task<ResourceContents> GetOverviewAsync(AccessContext access, OverviewQueries queries, string workspace, CancellationToken ct) =>
        ToJson($"auditmesh://workspaces/{workspace}/overview", await queries.GetAsync(access, Workspace(workspace), days: null, ct));

    [McpServerResource(UriTemplate = Workspaces + "/repositories/{repository}", Name = "repository", MimeType = Json), Description("A repository with its last audit.")]
    public static async Task<ResourceContents> GetRepositoryAsync(AccessContext access, OverviewQueries queries, string workspace, string repository, CancellationToken ct) =>
        ToJson($"auditmesh://workspaces/{workspace}/repositories/{repository}", await queries.GetRepositoryAsync(access, Workspace(workspace), Repository(repository)!.Value, ct));

    [McpServerResource(UriTemplate = Runs, Name = "run", MimeType = Json), Description("State and exact commits of an audit run.")]
    public static async Task<ResourceContents> GetRunAsync(AccessContext access, AuditQueries queries, string workspace, string run, CancellationToken ct) =>
        ToJson(RunUri(workspace, run), await queries.GetRunAsync(access, Workspace(workspace), Id(run, "run"), ct));

    [McpServerResource(UriTemplate = Runs + "/coverage", Name = "coverage", MimeType = Json), Description("What a run checked and what it did not.")]
    public static async Task<ResourceContents> GetCoverageAsync(AccessContext access, AuditQueries queries, string workspace, string run, CancellationToken ct) =>
        ToJson(RunUri(workspace, run) + "/coverage", await queries.GetCoverageAsync(access, Workspace(workspace), Id(run, "run"), ct));

    [McpServerResource(UriTemplate = Runs + "/graph", Name = "graph", MimeType = Json), Description("Links between the repositories of a run.")]
    public static async Task<ResourceContents> GetGraphAsync(AccessContext access, AuditQueries queries, string workspace, string run, CancellationToken ct) =>
        ToJson(RunUri(workspace, run) + "/graph", await queries.GetGraphAsync(access, Workspace(workspace), Id(run, "run"), changed: null, depth: null, ct));

    [McpServerResource(UriTemplate = Runs + "/report", Name = "report", MimeType = RunReport.MarkdownMediaType), Description("The report of a run for people.")]
    public static async Task<ResourceContents> GetReportAsync(AccessContext access, AuditQueries queries, string workspace, string run, CancellationToken ct) => new TextResourceContents
    {
        Uri = RunUri(workspace, run) + "/report",
        MimeType = RunReport.MarkdownMediaType,
        Text = Encoding.UTF8.GetString((await queries.GetReportAsync(access, Workspace(workspace), Id(run, "run"), ReportFormat.Markdown, ct)).Bytes),
    };

    [McpServerResource(UriTemplate = Findings, Name = "finding", MimeType = Json), Description("A finding with its reasoning, places and history.")]
    public static async Task<ResourceContents> GetFindingAsync(AccessContext access, AuditQueries queries, string workspace, string finding, CancellationToken ct) =>
        ToJson(FindingUri(workspace, finding), await queries.GetFindingAsync(access, Workspace(workspace), Id(finding, "finding"), ct));

    [McpServerResource(UriTemplate = Findings + "/evidence", Name = "evidence", MimeType = Json), Description("Lines of source code that prove a finding.")]
    public static async Task<ResourceContents> GetEvidenceAsync(AccessContext access, AuditQueries queries, string workspace, string finding, CancellationToken ct) =>
        ToJson(FindingUri(workspace, finding) + "/evidence", await queries.GetEvidenceAsync(access, Workspace(workspace), Id(finding, "finding"), ct));

    private static string RunUri(string workspace, string run) => $"auditmesh://workspaces/{workspace}/runs/{run}";

    private static string FindingUri(string workspace, string finding) => $"auditmesh://workspaces/{workspace}/findings/{finding}";

    private static TextResourceContents ToJson<T>(string uri, T value) => new() { Uri = uri, MimeType = Json, Text = JsonSerializer.Serialize(value, AuditMeshJson.Options) };
}
