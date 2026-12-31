using Levante.AuditMesh.Application.Access;
using Levante.AuditMesh.Application.Commands;
using Levante.AuditMesh.Application.Queries;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using static Levante.AuditMesh.Host.Mcp.McpArguments;

namespace Levante.AuditMesh.Host.Mcp;

/// <summary>Proposes ids for the arguments of prompts and resources. It reads with the same queries, so it cannot name what is hidden.</summary>
internal static class McpCompletion
{
    /// <summary>The bound of the protocol for one answer.</summary>
    private const int MaxValues = 100;

    public static async ValueTask<CompleteResult> CompleteAsync(RequestContext<CompleteRequestParams> request, CancellationToken ct)
    {
        IReadOnlyList<string> found;
        try
        {
            found = await FindAsync(request, ct);
        }
        catch (Exception exception) when (exception is ObjectNotFoundException or AccessForbiddenException or InvalidCommandException)
        {
            // Half of a word is normal here, and a hidden workspace has to look like a missing one.
            found = [];
        }

        var fitting = found.Where(item => item.StartsWith(request.Params!.Argument.Value, StringComparison.OrdinalIgnoreCase)).ToList();
        return new CompleteResult { Completion = new Completion { Values = [.. fitting.Take(MaxValues)], HasMore = fitting.Count > MaxValues } };
    }

    /// <returns>The newest runs and findings. Older ones are found with the lists.</returns>
    private static async Task<IReadOnlyList<string>> FindAsync(RequestContext<CompleteRequestParams> request, CancellationToken ct)
    {
        var services = request.Services!;
        var access = services.GetRequiredService<AccessContext>();
        var queries = services.GetRequiredService<AuditQueries>();
        var name = request.Params!.Argument.Name;
        if (name == "workspace")
        {
            return [.. (await queries.ListWorkspacesAsync(access, ct)).Select(static item => item.Id.Value)];
        }

        if (request.Params.Context?.Arguments?.TryGetValue("workspace", out var text) != true)
        {
            return [];
        }

        var workspace = Workspace(text!);
        var page = PageRequest.Create(cursor: null, PageRequest.MaxLimit);
        return name switch
        {
            "repository" => [.. (await queries.GetWorkspaceAsync(access, workspace, ct)).Repositories.Select(static item => item.Id.Value)],
            "run" => [.. (await queries.ListRunsAsync(access, workspace, new RunFilter(), page, ct)).Items.Select(static item => item.Id.ToString())],
            "finding" => [.. (await queries.ListFindingsAsync(access, workspace, new FindingFilter(), page, ct)).Items.Select(static item => item.Id.ToString())],
            _ => [],
        };
    }
}
