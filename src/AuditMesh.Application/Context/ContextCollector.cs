using System.Text;
using System.Text.Json;
using Levante.AuditMesh.Application.Artifacts;
using Levante.AuditMesh.Application.Graph;
using Levante.AuditMesh.Application.Planning;
using Levante.AuditMesh.Application.Security;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Findings;
using Levante.AuditMesh.Domain.Graph;
using Levante.AuditMesh.Domain.Runs;

namespace Levante.AuditMesh.Application.Context;

public sealed record CollectedContext(IReadOnlyList<ContextCall> Calls, IReadOnlyList<EvidenceArtifact> Artifacts);

/// <summary>
/// Asks the approved servers about the links of a run, once and before the analysis: all units see the same answer, and the number of
/// calls is known in advance. An agent cannot ask anything. A run keeps the settings it was created with, but an approval has to hold now.
/// </summary>
public sealed class ContextCollector(IContextGateway gateway, ISettingsStore current, IConnectionStore connections, ArtifactService storage, TimeProvider time)
{
    public const string MediaType = "text/plain";

    public async Task<CollectedContext> CollectAsync(AuditRun run, WorkspaceSettings settings, AuditPlan plan, CancellationToken ct)
    {
        List<ContextCall> calls = [];
        List<EvidenceArtifact> artifacts = [];
        var units = plan.Units.Where(static unit => unit is { Status: UnitStatus.Planned, RelatedRepository: not null }).ToList();
        foreach (var server in settings.ContextServers.Where(static item => item.Enabled))
        {
            var approved = await FindApprovedAsync(run.Workspace, server, ct);
            var asked = Questions(server, units, plan.Edges).ToLookup(item => approved.Contains((item.Question.Capability.Name, item.Question.Capability.Digest)));
            List<(ContextQuestion Question, List<AnalysisUnit> Users)> questions = [.. asked[true], .. asked[false]];
            if (questions.Count == 0)
            {
                continue;
            }

            var started = time.GetUtcNow();
            var allowed = asked[true].Take(server.MaxCallsPerRun).Select(static item => item.Question).ToList();
            var answers = allowed.Count == 0 ? [] : await gateway.AskAsync(server, allowed, ct);
            foreach (var (index, (question, users)) in questions.Index())
            {
                var answer = index >= asked[true].Count() ? new ContextAnswer(ContextStatus.Denied, "The approval was withdrawn after the run was created.")
                    : index < answers.Count ? answers[index]
                    : new ContextAnswer(ContextStatus.Skipped, $"The limit of {server.MaxCallsPerRun} calls is reached.");
                EvidenceArtifact? artifact = null;
                if (answer.Text is { } text)
                {
                    IReadOnlyList<RepositoryId> repositories = [.. users.SelectMany(static unit => (RepositoryId[])[unit.Repository, unit.RelatedRepository!.Value]).Distinct()];
                    artifact = await storage.SaveAsync(run.Workspace, repositories, MediaType, Sensitivity.Source, Encoding.UTF8.GetBytes(Redactor.Redact(text)), ct);
                    artifacts.Add(artifact);
                }

                calls.Add(new ContextCall
                {
                    Id = Guid.CreateVersion7(),
                    RunId = run.Id,
                    Server = server.Id,
                    Capability = question.Capability.Name,
                    Digest = question.Capability.Digest,
                    Arguments = JsonSerializer.Serialize(question.Arguments, AuditMeshJson.Options),
                    Units = [.. users.Select(static unit => unit.Key)],
                    Status = answer.Status,
                    Reason = answer.Reason,
                    ServerVersion = answer.ServerVersion,
                    RequestedAt = started,
                    DurationMs = (int)answer.Duration.TotalMilliseconds,
                    Sha256 = artifact?.Sha256,
                    Size = (int?)artifact?.Size,
                });
            }
        }

        return new CollectedContext(calls, artifacts);
    }

    /// <summary>What the current settings still approve of the server. Another address is another server.</summary>
    private async Task<HashSet<(string Name, string Digest)>> FindApprovedAsync(WorkspaceId workspace, ContextServerSettings server, CancellationToken ct) =>
        !(await connections.ListAsync(workspace, ct)).Any(item => item.Server == server.Id && item.Suspended)
        && (await current.FindAsync(workspace, ct))?.ContextServers.FirstOrDefault(item => item.Id == server.Id) is { Enabled: true } now && now.Url == server.Url
            ? [.. now.Capabilities.Select(static item => (item.Name, item.Digest))]
            : [];

    /// <summary>The same question for several units is asked once. Units with a higher risk go first.</summary>
    private static List<(ContextQuestion Question, List<AnalysisUnit> Users)> Questions(
        ContextServerSettings server, IReadOnlyList<AnalysisUnit> units, IReadOnlyList<GraphEdge> edges)
    {
        Dictionary<string, (ContextQuestion Question, List<AnalysisUnit> Users)> questions = [];
        foreach (var unit in units)
        {
            foreach (var edge in edges.Where(edge => edge.IsCurrent && ContractPlanner.UnitKey(edge) == unit.Key))
            {
                foreach (var capability in server.Capabilities)
                {
                    var arguments = capability.Arguments.ToDictionary(static item => item.Key, item => ContextArguments.Fill(item.Value, edge));
                    var key = JsonSerializer.Serialize((string[])[capability.Name, .. arguments.SelectMany(static item => (string[])[item.Key, item.Value])]);
                    if (!questions.TryGetValue(key, out var question))
                    {
                        questions[key] = question = (new ContextQuestion(capability, arguments), []);
                    }

                    if (!question.Users.Contains(unit))
                    {
                        question.Users.Add(unit);
                    }
                }
            }
        }

        return [.. questions.Values];
    }
}
