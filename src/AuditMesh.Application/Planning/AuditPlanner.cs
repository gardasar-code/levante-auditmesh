using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Levante.AuditMesh.Application.Agents;
using Levante.AuditMesh.Application.Alerts;
using Levante.AuditMesh.Application.Graph;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Graph;
using Levante.AuditMesh.Domain.Runs;

namespace Levante.AuditMesh.Application.Planning;

/// <param name="Inventory">The files.</param>
/// <param name="Settings">Settings of the repository.</param>
/// <param name="Changed">Paths changed since the baseline.</param>
/// <param name="Checked">Hashes of units checked by earlier runs.</param>
public sealed record PlanSource(
    RepositoryInventory Inventory, RepositorySettings Settings, IReadOnlySet<string> Changed, IReadOnlySet<string> Checked)
{
    /// <summary>What static analysis tools say about the files.</summary>
    public IReadOnlyList<Alert> Alerts { get; init; } = [];
}

public sealed record AuditPlan(IReadOnlyList<AnalysisUnit> Units, IReadOnlyList<CoverageGap> Gaps, IReadOnlyList<GraphEdge> Edges)
{
    public IReadOnlyList<ContextCall> Context { get; init; } = [];
}

/// <summary>
/// Cuts repositories into units of work. A pure function. There is no expected number of defects anywhere: an empty answer is as good
/// as any other.
/// </summary>
public static class AuditPlanner
{
    internal const int ChangedRisk = 1000;

    public static AuditPlan Create(
        AuditRun run, LimitSettings limits, IReadOnlyList<PlanSource> sources, IReadOnlyDictionary<RepositoryId, bool> incremental, IReadOnlyList<GraphEdge> edges)
    {
        List<(AnalysisUnit Unit, bool Fresh)> units = [];
        List<CoverageGap> gaps = [];
        foreach (var source in sources)
        {
            gaps.AddRange(source.Inventory.Skipped
                .GroupBy(static item => (Kind: item.Class.Gap!.Value, Reason: item.Class.Reason!))
                .OrderBy(static group => group.Key.Kind).ThenBy(static group => group.Key.Reason, StringComparer.Ordinal)
                .Select(group => new CoverageGap
                {
                    RunId = run.Id,
                    Repository = source.Settings.Id,
                    Kind = group.Key.Kind,
                    Reason = group.Key.Reason,
                    Files = group.Count(),
                    Examples = [.. group.Select(static item => item.Path).Take(CoverageGap.MaxExamples)],
                }));
            if (source.Inventory.Contracts.Unreadable is { Count: > 0 } unreadable)
            {
                gaps.Add(new CoverageGap
                {
                    RunId = run.Id,
                    Repository = source.Settings.Id,
                    Kind = GapKind.Unsupported,
                    Reason = "The file describes contracts or projects and cannot be read, so its contracts are not known.",
                    Files = unreadable.Count,
                    Examples = [.. unreadable.Order(StringComparer.Ordinal).Take(CoverageGap.MaxExamples)],
                });
            }

            if (run.Mode != RunMode.CrossRepository)
            {
                units.AddRange(Units(run, limits, source));
            }
        }

        if (run.Proposal is not null)
        {
            // The rest of the repository is the business of the audits of its branch.
            units.RemoveAll(static item => item.Unit.Risk < ChangedRisk);
        }

        foreach (var (unit, fresh, left) in ContractPlanner.Units(run.Id, limits, sources, edges))
        {
            units.Add((unit, fresh));
            gaps.AddRange(left);
        }

        var place = 0;
        return new AuditPlan(
            [
                .. units
                    // What nobody has looked at yet goes first, so several runs cover more than one.
                    .OrderBy(static item => item.Fresh ? 0 : 1)
                    .ThenByDescending(static item => item.Unit.Risk)
                    .ThenBy(static item => item.Unit.Key, StringComparer.Ordinal)
                    .Select(item => !item.Fresh && incremental.Where(repository => item.Unit.Covers(repository.Key)).All(static repository => repository.Value)
                        ? item.Unit with { Status = UnitStatus.Reused, Reason = "The same content was checked by an earlier run." }
                        : ++place > limits.MaxUnits
                            ? item.Unit with { Status = UnitStatus.Deferred, Reason = $"The limit of {limits.MaxUnits} units (limits.maxUnits) is reached. The next audit begins with what was never checked." }
                            : item.Unit),
            ],
            // Several links can leave files of the same repository out.
            [
                .. gaps.GroupBy(static gap => (gap.Repository, gap.Kind, gap.Reason)).Select(static group => group.First() with
                {
                    Files = group.Sum(static gap => gap.Files),
                    Examples = [.. group.SelectMany(static gap => gap.Examples).Distinct().Take(CoverageGap.MaxExamples)],
                }),
            ],
            edges);
    }

    private static IEnumerable<(AnalysisUnit Unit, bool Fresh)> Units(AuditRun run, LimitSettings limits, PlanSource source)
    {
        var components = source.Inventory.Manifests
            .Where(static path => !path.EndsWith(".props", StringComparison.Ordinal))
            .Select(static path => path.Contains('/', StringComparison.Ordinal) ? path[..path.LastIndexOf('/')] : string.Empty)
            .Append(string.Empty).Distinct().OrderByDescending(static path => path.Length).ToList();
        var groups = source.Inventory.Files
            .GroupBy(file => (Component: components.First(path => path.Length == 0 || file.Path.StartsWith(path + "/", StringComparison.Ordinal)), file.Language))
            .OrderBy(static group => group.Key.Component, StringComparer.Ordinal).ThenBy(static group => group.Key.Language);
        var alerts = source.Alerts.ToLookup(static alert => alert.Path, StringComparer.Ordinal);
        foreach (var group in groups)
        {
            var number = 0;
            foreach (var files in Split(group, limits.MaxUnitBytes))
            {
                number++;
                foreach (var profile in source.Settings.Profiles.Select(id => ProfileCatalog.Find(id, group.Key.Language)).OfType<ProfileDefinition>())
                {
                    var hash = Hash(profile, files, alerts);
                    yield return (
                        new AnalysisUnit
                        {
                            RunId = run.Id,
                            Key = $"{source.Settings.Id}/{(group.Key.Component.Length == 0 ? "." : group.Key.Component)}#{group.Key.Language}{number}/{profile.Id}",
                            Repository = source.Settings.Id,
                            Profile = profile.Id,
                            ProfileVersion = profile.Version,
                            Files = [.. files.Select(static file => file.Path)],
                            Bytes = files.Sum(static file => file.Bytes),
                            ContentHash = hash,
                            Risk = files.Max(static file => file.Risk) + (files.Any(file => source.Changed.Contains(file.Path)) ? ChangedRisk : 0),
                        },
                        !source.Checked.Contains(hash));
                }
            }
        }
    }

    /// <summary>Neighbors stay together. A single larger file gets a unit of its own: its size is already limited.</summary>
    private static IEnumerable<List<SourceFile>> Split(IEnumerable<SourceFile> files, int maxBytes)
    {
        List<SourceFile> current = [];
        long size = 0;
        foreach (var file in files.OrderBy(static file => file.Path, StringComparer.Ordinal))
        {
            if (current.Count > 0 && size + file.Bytes > maxBytes)
            {
                yield return current;
                (current, size) = ([], 0);
            }

            current.Add(file);
            size += file.Bytes;
        }

        if (current.Count > 0)
        {
            yield return current;
        }
    }

    /// <summary>A new alert is a new question. Without alerts the hash is the one of the time before there were any.</summary>
    internal static string Hash(ProfileDefinition profile, IEnumerable<SourceFile> files, ILookup<string, Alert>? alerts = null)
    {
        var text = new StringBuilder($"unit/1\0{profile.Id}\0{profile.Language}\0{profile.Version}\0{PromptCatalog.CurrentVersion(profile.Id)}\0");
        foreach (var file in files)
        {
            text.Append(file.Path).Append('\0').Append(file.ObjectId).Append('\0');
            foreach (var alert in alerts?[file.Path] ?? [])
            {
                text.Append(CultureInfo.InvariantCulture, $"alert\0{alert.Tool}\0{alert.Rule}\0{alert.StartLine}-{alert.EndLine}\0");
            }
        }

        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
    }
}
