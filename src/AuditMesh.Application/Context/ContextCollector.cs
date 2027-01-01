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
/// Asks the approved servers about the links and the files of a run, once and before the analysis: all units see the same answer, and the number of
/// calls is known in advance. An agent cannot ask anything. A run keeps the settings it was created with, but an approval has to hold now.
/// </summary>
public sealed class ContextCollector(IContextGateway gateway, ISettingsStore current, IConnectionStore connections, ArtifactService storage, TimeProvider time)
{
    public const string MediaType = "text/plain";

    public async Task<CollectedContext> CollectAsync(AuditRun run, WorkspaceSettings settings, AuditPlan plan, IReadOnlyDictionary<RepositoryId, CommitSha> commits, CancellationToken ct)
    {
        List<ContextCall> calls = [];
        List<EvidenceArtifact> artifacts = [];
        var units = plan.Units.Where(static unit => unit.Status == UnitStatus.Planned).ToList();
        foreach (var server in settings.ContextServers.Where(static item => item.Enabled))
        {
            var approved = await FindApprovedAsync(run.Workspace, server, ct);
            var asked = Questions(server, units, plan.Edges, commits).ToLookup(item => FindProblem(approved, item.Question, item.Users) is null);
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
                var answer = FindProblem(approved, question, users) is { } problem ? new ContextAnswer(ContextStatus.Denied, problem)
                    : index < answers.Count ? answers[index]
                    : new ContextAnswer(ContextStatus.Skipped, $"The limit of {server.MaxCallsPerRun} calls is reached.");
                EvidenceArtifact? artifact = null;
                if (answer.Text is { } text)
                {
                    IReadOnlyList<RepositoryId> repositories = [.. users.SelectMany(Repositories).Distinct()];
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

    private static IEnumerable<RepositoryId> Repositories(AnalysisUnit unit) => unit.RelatedRepository is { } related ? [unit.Repository, related] : [unit.Repository];

    /// <summary>The server as it is approved now. Another address, version or kind is another server.</summary>
    private async Task<ContextServerSettings?> FindApprovedAsync(WorkspaceId workspace, ContextServerSettings server, CancellationToken ct) =>
        !(await connections.ListAsync(workspace, ct)).Any(item => item.Server == server.Id && item.Suspended)
        && (await current.FindAsync(workspace, ct))?.ContextServers.FirstOrDefault(item => item.Id == server.Id) is { Enabled: true } now
        && (now.Url, now.Version, now.Kind) == (server.Url, server.Version, server.Kind)
            ? now
            : null;

    private string? FindProblem(ContextServerSettings? approved, ContextQuestion question, IReadOnlyList<AnalysisUnit> users) =>
        approved is null || !approved.Covers(users.SelectMany(Repositories)) || !approved.Capabilities.Any(item => IsSame(item, question.Capability))
            ? "The approval was withdrawn after the run was created."
            : approved.IsExpired(time.GetUtcNow()) ? "The approval has ended. Somebody has to look at the server again." : null;

    /// <summary>The arguments belong to the approval: they are what leaves the installation.</summary>
    private static bool IsSame(ContextCapabilitySettings first, ContextCapabilitySettings second) =>
        (first.Tool, first.Resource, first.Digest) == (second.Tool, second.Resource, second.Digest)
        && first.Arguments.Count == second.Arguments.Count && first.Arguments.All(item => second.Arguments.TryGetValue(item.Key, out var value) && value == item.Value);

    /// <summary>The same question for several units is asked once. Units with a higher risk go first.</summary>
    private static List<(ContextQuestion Question, List<AnalysisUnit> Users)> Questions(
        ContextServerSettings server, IReadOnlyList<AnalysisUnit> units, IReadOnlyList<GraphEdge> edges, IReadOnlyDictionary<RepositoryId, CommitSha> commits)
    {
        Dictionary<string, (ContextQuestion Question, List<AnalysisUnit> Users)> questions = [];
        foreach (var unit in units.Where(unit => server.Covers(Repositories(unit))))
        {
            var isLink = unit.RelatedRepository is not null;
            var links = isLink ? edges.Where(edge => edge.IsCurrent && ContractPlanner.UnitKey(edge) == unit.Key).ToArray<GraphEdge?>() : [null];
            foreach (var edge in links)
            {
                foreach (var capability in server.Capabilities.Where(item => ContextArguments.IsAboutLink(server.Kind, item) == isLink))
                {
                    var arguments = ContextArguments.Fill(capability, name => name switch
                    {
                        "contract" => edge!.Contract,
                        "type" => edge!.Type.ToString().ToLowerInvariant(),
                        "provider" => edge!.Provider!.Value.Value,
                        "consumer" => edge!.Consumer!.Value.Value,
                        "repository" => unit.Repository.Value,
                        "profile" => unit.Profile,
                        "commit" => commits[unit.Repository].Value,
                        "directory" => DirectoryOf(unit.Files),
                        _ => throw new InvalidOperationException($"The placeholder '{name}' is not known."),
                    });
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

    /// <summary>The deepest directory with all files of a unit. The root is a dot.</summary>
    private static string DirectoryOf(IReadOnlyList<string> files)
    {
        var common = files[0].Split('/')[..^1];
        foreach (var file in files.Skip(1))
        {
            common = common[..common.Zip(file.Split('/')[..^1]).TakeWhile(static pair => pair.First == pair.Second).Count()];
        }

        return common.Length == 0 ? "." : string.Join('/', common);
    }
}
