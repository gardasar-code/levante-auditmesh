using Levante.AuditMesh.Tests.Fixtures;

namespace Levante.AuditMesh.Evaluation;

/// <summary>A frozen set of commits and everything that is known about it.</summary>
/// <param name="Name">Repositories with the names of their commits.</param>
/// <param name="Commits">Repository → name of the commit.</param>
/// <param name="Cases">The right answers.</param>
public sealed record Scenario(string Name, IReadOnlyDictionary<string, string> Commits, IReadOnlyList<ExpectedCase> Cases);

/// <param name="Id">From <c>labels.json</c>.</param>
/// <param name="Rule">A claim with another rule is another claim.</param>
/// <param name="IsDefect">False: correct code that looks like a defect.</param>
/// <param name="Places">A claim has to name all of them.</param>
public sealed record ExpectedCase(string Id, string Rule, bool IsDefect, IReadOnlyList<Place> Places);

public sealed record Place(string Repository, string Path, int StartLine, int EndLine)
{
    public bool Overlaps(Place other) =>
        Repository == other.Repository && Path == other.Path && StartLine <= other.EndLine && other.StartLine <= EndLine;
}

public static class Answers
{
    /// <param name="labels">All cases.</param>
    /// <param name="read">Text of a file: repository, name of the commit, path. Null when it does not exist.</param>
    public static async Task<IReadOnlyList<Scenario>> CreateAsync(FixtureLabels labels, Func<string, string, string, Task<string?>> read)
    {
        var snapshots = labels.Cases.Where(static item => item.Kind is FixtureKind.Defect or FixtureKind.Counterexample).Select(static item => item.Snapshot).ToList();
        List<Scenario> scenarios = [];
        foreach (var commits in snapshots)
        {
            var name = string.Join(" + ", commits.OrderBy(static item => item.Key, StringComparer.Ordinal).Select(static item => $"{item.Key}@{item.Value}"));
            // A part of a larger set would only repeat it.
            if (scenarios.Exists(item => item.Name == name)
                || snapshots.Exists(other => other.Count > commits.Count && commits.All(item => other.GetValueOrDefault(item.Key) == item.Value)))
            {
                continue;
            }

            List<ExpectedCase> cases = [];
            foreach (var label in labels.Cases.Where(static item => item.Kind is FixtureKind.Defect or FixtureKind.Counterexample))
            {
                // The same code can be labelled for two commits. It is still one defect.
                if (await FindAsync(label, commits, read) is { } found && !cases.Exists(item => item.Rule == found.Rule && item.Places.SequenceEqual(found.Places)))
                {
                    cases.Add(found);
                }
            }

            scenarios.Add(new Scenario(name, commits, cases));
        }

        return scenarios;
    }

    /// <summary>A case belongs to every set of commits that has its code, also at other lines. Otherwise a true claim would count as wrong.</summary>
    private static async Task<ExpectedCase?> FindAsync(FixtureCase label, IReadOnlyDictionary<string, string> commits, Func<string, string, string, Task<string?>> read)
    {
        List<Place> places = [];
        foreach (var anchor in label.Anchors)
        {
            if (!commits.TryGetValue(anchor.Repository, out var commit)
                || await read(anchor.Repository, commit, anchor.Path) is not { } text
                || await read(anchor.Repository, label.Snapshot[anchor.Repository], anchor.Path) is not { } labelled
                || Locate(text.Split('\n'), anchor.Text(labelled).Split('\n'), anchor.StartLine) is not { } line)
            {
                return null;
            }

            // A document explains the defect, but nobody has to quote it.
            if (anchor.Symbol is not null || label.Anchors.All(static item => item.Symbol is null))
            {
                places.Add(new Place(anchor.Repository, anchor.Path, line, line + anchor.EndLine - anchor.StartLine));
            }
        }

        return new ExpectedCase(label.Id, label.Rule, label.Kind == FixtureKind.Defect, places);
    }

    private static int? Locate(string[] text, string[] wanted, int expected)
    {
        var lines = Enumerable.Range(1, Math.Max(0, text.Length - wanted.Length + 1))
            .Where(line => text.AsSpan(line - 1, wanted.Length).SequenceEqual(wanted)).ToList();
        return lines.Count == 0 ? null : lines.MinBy(line => Math.Abs(line - expected));
    }
}
