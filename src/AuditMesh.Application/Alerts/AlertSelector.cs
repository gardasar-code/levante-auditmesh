using Levante.AuditMesh.Application.Artifacts;
using Levante.AuditMesh.Application.Planning;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Application.Sources;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Alerts;
using Levante.AuditMesh.Domain.Findings;
using Levante.AuditMesh.Domain.Runs;

namespace Levante.AuditMesh.Application.Alerts;

/// <summary>Alerts one run uses for one repository, ready to be stored together with the plan.</summary>
public sealed record SelectedAlerts(IReadOnlyList<Alert> Alerts, IReadOnlyList<AlertUse> Uses, IReadOnlyList<EvidenceArtifact> Artifacts);

/// <summary>Finds the alerts that still fit a snapshot: their file has to be the same as when the tool has looked at it.</summary>
public sealed class AlertSelector(ISourceStore sources, IAlertStore store, IArtifactFiles files, ArtifactService artifacts)
{
    /// <summary>Uploads of other branches are passed over, but not without an end.</summary>
    private const int MaxImports = 30;

    public async Task<SelectedAlerts> SelectAsync(AuditRun run, WorkspaceSettings settings, RepositorySettings repository, CommitSha commit, RepositoryInventory inventory, CancellationToken ct)
    {
        List<AlertUse> uses = [];
        List<EvidenceArtifact> stored = [];
        Dictionary<(string, string, string, int, int), Alert> chosen = [];
        var paths = inventory.Files.Select(static file => file.Path).ToHashSet(StringComparer.Ordinal);
        foreach (var source in settings.AlertSources.Where(source => source.Enabled && source.Repositories.Contains(repository.Id)))
        {
            foreach (var tool in source.Tools)
            {
                var use = new AlertUse { RunId = run.Id, Repository = repository.Id, Source = source.Id, Tool = tool };
                var (import, follows) = await FindAsync(run.Workspace, repository, source.Id, tool, commit, ct);
                if (import is null)
                {
                    uses.Add(use with { Reason = "No result was uploaded." });
                    continue;
                }

                use = use with { ToolVersion = import.ToolVersion, ImportId = import.Id, Commit = import.Commit };
                if (import.Sha256 is not { } sha256)
                {
                    uses.Add(use);
                    continue;
                }

                if (AlertSet.Read(await files.ReadAsync(run.Workspace, sha256, ct), sha256) is not { } set)
                {
                    uses.Add(use with { Reason = "The stored result was removed when its retention ended. Upload it again." });
                    continue;
                }

                // The retention counts from the last run that uses it.
                stored.Add(await artifacts.SaveAsync(run.Workspace, [repository.Id], AlertSet.MediaType, Sensitivity.Source, set.Write(), ct));
                if (!follows)
                {
                    uses.Add(use with { Stale = set.Alerts.Count, Reason = "The checked commit does not continue the commit of the result." });
                    continue;
                }

                var changed = import.Commit == commit
                    ? []
                    : (await sources.ListChangesAsync(run.Workspace, repository, import.Commit, commit, ct)).ToHashSet(StringComparer.Ordinal);
                var (current, stale, outside, duplicates) = (0, 0, 0, 0);
                foreach (var alert in set.Alerts)
                {
                    if (changed.Contains(alert.Path))
                    {
                        stale++;
                    }
                    else if (!paths.Contains(alert.Path))
                    {
                        outside++;
                    }
                    else if (chosen.TryAdd(alert.Identity, alert with { Source = source.Id }))
                    {
                        current++;
                    }
                    else
                    {
                        duplicates++;
                    }
                }

                uses.Add(use with { Current = current, Stale = stale, Outside = outside, Duplicates = duplicates });
            }
        }

        if (chosen.Count == 0)
        {
            return new SelectedAlerts([], uses, stored);
        }

        List<Alert> alerts =
        [
            .. chosen.Values.OrderBy(static item => item.Path, StringComparer.Ordinal).ThenBy(static item => item.StartLine).ThenBy(static item => item.EndLine)
                .ThenBy(static item => item.Tool, StringComparer.Ordinal).ThenBy(static item => item.Rule, StringComparer.Ordinal),
        ];
        var selected = await artifacts.SaveAsync(
            run.Workspace, [repository.Id], AlertSet.MediaType, Sensitivity.Source,
            new AlertSet { SchemaVersion = AlertSet.CurrentVersion, Repository = repository.Id, Alerts = alerts }.Write(), ct);
        return new SelectedAlerts(alerts, [.. uses.Select(use => use with { Sha256 = selected.Sha256 })], [.. stored.Append(selected).DistinctBy(static item => item.Sha256)]);
    }

    /// <summary>The newest result the checked commit continues. When there is none, the newest one says what is missing.</summary>
    private async Task<(AlertImport? Import, bool Follows)> FindAsync(WorkspaceId workspace, RepositorySettings repository, string source, string tool, CommitSha commit, CancellationToken ct)
    {
        var imports = await store.ListForAsync(workspace, repository.Id, source, tool, commit, MaxImports, ct);
        foreach (var import in imports)
        {
            if (import.Commit == commit || await sources.FindBaselineProblemAsync(workspace, repository, import.Commit, commit, ct) is null)
            {
                return (import, true);
            }
        }

        return (imports is [var newest, ..] ? newest : null, false);
    }
}
