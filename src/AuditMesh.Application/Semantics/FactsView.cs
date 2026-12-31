using System.Text.Json;
using Levante.AuditMesh.Application.Agents;
using Levante.AuditMesh.Application.Artifacts;
using Levante.AuditMesh.Application.Security;
using Levante.AuditMesh.Domain;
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
        List<CodeFacts> facts = [];
        foreach (var reference in (await store.ListAsync(run.Id, ct)).Where(item => unit.Covers(item.Repository)))
        {
            // Facts that are gone are a smaller help and not an error.
            if (CodeFacts.Read(await files.ReadAsync(run.Workspace, reference.Sha256, ct), reference.Sha256) is { } module)
            {
                facts.Add(module);
            }
        }

        return Create(facts, repository => unit.FilesOf(repository));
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
