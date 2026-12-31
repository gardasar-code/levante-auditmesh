using System.Text.Json;
using Levante.AuditMesh.Application.Artifacts;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Alerts;
using Levante.AuditMesh.Domain.Runs;

namespace Levante.AuditMesh.Application.Alerts;

/// <summary>The alerts a run has chosen.</summary>
public sealed class AlertsView(IAlertStore store, IArtifactFiles files)
{
    public const int MaxBytes = 16 * 1024;

    /// <summary>
    /// For an agent: the alerts in the files of one unit, small enough. The verifier never gets them, because a defect has to be proven by the
    /// code alone. A link between repositories has none either: a tool sees only one side.
    /// </summary>
    /// <returns>Null when there are none.</returns>
    public async Task<object?> ReadAsync(AuditRun run, AnalysisUnit unit, CancellationToken ct)
    {
        if (unit.RelatedRepository is not null)
        {
            return null;
        }

        var wanted = unit.Files.ToHashSet(StringComparer.Ordinal);
        var alerts = await ReadAsync(run, unit.Repository, await store.ListUsesAsync(run.Id, ct), ct);
        return Create(unit.Repository, [.. alerts.Where(alert => wanted.Contains(alert.Path))]);
    }

    /// <summary>All chosen alerts of a repository. A file that is gone is a smaller help and not an error.</summary>
    internal async Task<IReadOnlyList<Alert>> ReadAsync(AuditRun run, RepositoryId repository, IReadOnlyList<AlertUse> uses, CancellationToken ct) =>
        uses.Where(use => use.Repository == repository).Select(static use => use.Sha256).FirstOrDefault(static item => item is not null) is { } sha256
            ? AlertSet.Read(await files.ReadAsync(run.Workspace, sha256, ct), sha256)?.Alerts ?? []
            : [];

    internal static object? Create(RepositoryId repository, IReadOnlyList<Alert> alerts)
    {
        List<object> described = [];
        var left = MaxBytes;
        foreach (var alert in alerts.OrderByDescending(static item => item.Level))
        {
            var item = new
            {
                repository,
                alert.Path,
                lines = $"{alert.StartLine}-{alert.EndLine}",
                alert.Tool,
                alert.Rule,
                alert.Level,
                alert.Message,
            };
            var size = JsonSerializer.SerializeToUtf8Bytes(item, AuditMeshJson.Options).Length;
            if (size <= left)
            {
                left -= size;
                described.Add(item);
            }
        }

        return described.Count == 0 ? null : new { items = described, omitted = alerts.Count - described.Count };
    }
}
