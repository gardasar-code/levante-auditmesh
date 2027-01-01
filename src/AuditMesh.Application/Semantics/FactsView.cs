using System.Text.Json;
using Levante.AuditMesh.Application.Agents;
using Levante.AuditMesh.Application.Artifacts;
using Levante.AuditMesh.Application.Planning;
using Levante.AuditMesh.Application.Security;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Findings;
using Levante.AuditMesh.Domain.Runs;

namespace Levante.AuditMesh.Application.Semantics;

/// <summary>The part of the facts that belongs to one unit of work, small enough for an agent.</summary>
public sealed class FactsView(ICodeFactsStore store, IArtifactFiles files)
{
    public const int MaxBytes = 32 * 1024;

    private const int MaxPlaces = 20;

    /// <returns>Null when nothing is known about the files.</returns>
    public async Task<object?> ReadAsync(AuditRun run, AnalysisUnit unit, CancellationToken ct)
    {
        var facts = await LoadAsync(run, unit.Covers, ct);
        return Create(facts, repository => unit.FilesOf(repository));
    }

    /// <summary>Files that a reader of these places needs: what they use is declared there, or the places are used there.</summary>
    public async Task<IReadOnlyList<string>> FindRelatedAsync(AuditRun run, RepositoryId repository, IReadOnlyCollection<EvidenceAnchor> anchors, CancellationToken ct) =>
        Related(await LoadAsync(run, item => item == repository, ct), [.. anchors.Where(anchor => anchor.Repository == repository)]);

    internal static IReadOnlyList<string> Related(IReadOnlyList<CodeFacts> facts, IReadOnlyCollection<EvidenceAnchor> anchors)
    {
        var members = facts.SelectMany(static module => module.Files).SelectMany(static file => file.Members.Select(member => (file.Path, Member: member))).ToList();
        var quoted = members.Where(item => anchors.Any(anchor => anchor.Path == item.Path && anchor.StartLine <= item.Member.EndLine && anchor.EndLine >= item.Member.StartLine)).ToList();
        var used = quoted.SelectMany(static item => item.Member.State).Select(static item => item.Member).ToHashSet(StringComparer.Ordinal);
        var names = quoted.Select(static item => (item.Path, item.Member.Name)).ToHashSet();
        // First what decides about a value, then who passes it. Tests show wishes and not what happens.
        return
        [
            .. members.Where(item => used.Contains(item.Member.Name)).Select(static item => item.Path)
                .Concat(quoted.SelectMany(static item => item.Member.Calls).Select(static call => call.Path))
                .Concat(members.Where(item => item.Member.Calls.Any(call => names.Contains((call.Path, call.Member)))).Select(static item => item.Path))
                .Where(static path => !FileClassifier.IsTest(path)).Distinct(),
        ];
    }

    private async Task<IReadOnlyList<CodeFacts>> LoadAsync(AuditRun run, Func<RepositoryId, bool> wanted, CancellationToken ct)
    {
        List<CodeFacts> facts = [];
        foreach (var reference in (await store.ListAsync(run.Id, ct)).Where(item => wanted(item.Repository)))
        {
            // Facts that are gone are a smaller help and not an error.
            if (CodeFacts.Read(await files.ReadAsync(run.Workspace, reference.Sha256, ct), reference.Sha256) is { } module)
            {
                facts.Add(module);
            }
        }

        return facts;
    }

    internal static object? Create(IReadOnlyList<CodeFacts> facts, Func<RepositoryId, IReadOnlyList<string>> subjects)
    {
        var callers = facts
            .SelectMany(static item => item.Files.SelectMany(file => file.Members.SelectMany(member => member.Calls.Select(call =>
                (Target: (item.Repository, call.Path, call.Member), Caller: $"{file.Path}:{call.Line} {member.Name}")))))
            .ToLookup(static item => item.Target, static item => item.Caller);
        List<object> described = [];
        var left = MaxBytes;
        var omitted = 0;
        foreach (var module in facts)
        {
            var wanted = subjects(module.Repository).ToHashSet(StringComparer.Ordinal);
            foreach (var file in module.Files.Where(file => wanted.Contains(file.Path)))
            {
                List<object> notices = [.. file.Notices.Select(static item => new { item.Line, item.Code, text = Redactor.Redact(item.Text) }).Where(Fits)];
                List<object> members = [];
                foreach (var member in file.Members)
                {
                    // Members share their name with their overloads, so the callers are of all of them.
                    var calledBy = callers[(module.Repository, file.Path, member.Name)].Distinct().ToList();
                    var item = new
                    {
                        member.Name,
                        lines = $"{member.StartLine}-{member.EndLine}",
                        member.Flow,
                        calls = member.Calls.Select(static call => $"{call.Line}: {call.Path} {call.Member}").Distinct().Take(MaxPlaces),
                        calledBy = calledBy.Take(MaxPlaces),
                        state = member.State.Take(MaxPlaces),
                        more = Math.Max(0, member.Calls.Count - MaxPlaces) + Math.Max(0, calledBy.Count - MaxPlaces) + Math.Max(0, member.State.Count - MaxPlaces),
                    };
                    if (Fits(item))
                    {
                        members.Add(item);
                    }
                }

                omitted += file.Members.Count - members.Count + file.Notices.Count - notices.Count;
                described.Add(new { module.Repository, file.Path, module.Tool, file.BrokenLine, members, notices });
            }
        }

        return described.Count == 0 ? null : new { files = described, omitted };

        bool Fits(object item)
        {
            var size = JsonSerializer.SerializeToUtf8Bytes(item, AuditMeshJson.Options).Length;
            if (size > left)
            {
                return false;
            }

            left -= size;
            return true;
        }
    }
}
