using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using Levante.AuditMesh.Application.Planning;
using Levante.AuditMesh.Application.Security;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Application.Sources;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Findings;
using Levante.AuditMesh.Domain.Runs;

namespace Levante.AuditMesh.Application.Agents;

/// <param name="Repository">Where the text is from.</param>
/// <param name="Commit">Commit of the snapshot.</param>
/// <param name="Path">Path in the snapshot.</param>
/// <param name="Subject">The file is to be analyzed. Otherwise it only helps to understand.</param>
/// <param name="Text">Content as it is, credentials included.</param>
public sealed record EvidenceDocument(RepositoryId Repository, CommitSha Commit, string Path, bool Subject, string Text)
{
    /// <summary>A trailing line break does not start another line.</summary>
    public IReadOnlyList<string> Lines { get; } = Split(Text);

    public string Hash(int startLine, int endLine) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Excerpt(startLine, endLine))));

    public string Excerpt(int startLine, int endLine) => string.Join('\n', Lines.Skip(startLine - 1).Take(endLine - startLine + 1));

    private static string[] Split(string text)
    {
        var lines = text.Split('\n');
        return lines is [.., ""] ? lines[..^1] : lines;
    }
}

/// <summary>What one agent call gets to see. Places outside of it do not count as evidence.</summary>
public sealed partial class EvidenceSet(IReadOnlyList<EvidenceDocument> documents)
{
    public const int MaxContextBytes = 64 * 1024;

    /// <summary>
    /// Only what JSON itself needs is escaped. Otherwise every letter of a language other than English and every bracket of a generic type takes
    /// six characters, which costs tokens and is hard to read.
    /// </summary>
    private static readonly JsonSerializerOptions Readable = new(AuditMeshJson.Options) { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public IReadOnlyList<EvidenceDocument> Documents { get; } = documents;

    /// <summary>
    /// The form for an agent: every line has its number, and values that look like credentials are removed. In a JSON string no
    /// text can end the document and continue as an instruction.
    /// </summary>
    public string Render(object? statement = null, object? analysis = null, object? alerts = null) => JsonSerializer.Serialize(
        new
        {
            // What all questions about a repository have in common goes first: servers that remember the beginning of a question read it once.
            documents = Documents.OrderBy(static item => item.Subject).Select(static item => new
            {
                item.Repository,
                item.Commit,
                item.Path,
                role = item.Subject ? "subject" : "context",
                text = string.Join('\n', Split(Redactor.Redact(item.Text)).Select(static (line, index) => $"{index + 1}\t{line}")),
            }),
            analysis,
            alerts,
            statement,
        },
        Readable);

    /// <summary>Leaves documentation out until the question fits. What is to be analyzed always stays: without it the answer would be wrong.</summary>
    /// <param name="maxBytes">Null: there is no limit.</param>
    /// <param name="render">Makes the question.</param>
    public (EvidenceSet Shown, string Question, bool Fits) Fit(long? maxBytes, Func<EvidenceSet, string> render)
    {
        var shown = this;
        var question = render(shown);
        while (Encoding.UTF8.GetByteCount(question) > maxBytes && shown.Documents.LastOrDefault(static item => !item.Subject) is { } last)
        {
            shown = new EvidenceSet([.. shown.Documents.Where(item => item != last)]);
            question = render(shown);
        }

        return (shown, question, !(Encoding.UTF8.GetByteCount(question) > maxBytes));
    }

    /// <returns>The checked place, or the reason why it does not exist.</returns>
    public (EvidenceAnchor? Anchor, string? Problem) Check(EvidenceClaim claim)
    {
        if (Documents.FirstOrDefault(item => item.Repository == claim.Repository && item.Path == claim.Path) is not { } document)
        {
            return (null, "The file is not in the evidence.");
        }

        if (claim.EndLine > document.Lines.Count)
        {
            return (null, "The lines do not exist.");
        }

        if (string.IsNullOrWhiteSpace(document.Excerpt(claim.StartLine, claim.EndLine)))
        {
            return (null, "The lines are empty.");
        }

        // A qualified name is not written in the source, its last part is. Code outside of declarations has no name, and its lines are checked later.
        if (claim.Symbol is { } symbol and not EvidenceAnchor.TopLevel && !document.Text.Contains(symbol[(symbol.LastIndexOfAny(['.', '#', ':']) + 1)..], StringComparison.Ordinal))
        {
            return (null, "The symbol does not exist in the file.");
        }

        return (
            new EvidenceAnchor
            {
                Repository = claim.Repository,
                Commit = document.Commit,
                Path = claim.Path,
                Symbol = claim.Symbol,
                StartLine = claim.StartLine,
                EndLine = claim.EndLine,
                Sha256 = document.Hash(claim.StartLine, claim.EndLine),
            },
            null);
    }

    /// <summary>Files of one repository and its documentation, which can explain what is intended.</summary>
    /// <param name="sources">Where the files are.</param>
    /// <param name="workspace">Their workspace.</param>
    /// <param name="repository">Their repository.</param>
    /// <param name="snapshot">Their commit.</param>
    /// <param name="subjects">What is to be analyzed.</param>
    /// <param name="ct">Stops the reading.</param>
    /// <param name="related">Code that helps to understand it, the most important first.</param>
    public static async Task<IReadOnlyList<EvidenceDocument>> ReadAsync(
        ISourceStore sources, WorkspaceId workspace, RepositorySettings repository, RunSnapshot snapshot, IReadOnlyCollection<string> subjects, CancellationToken ct,
        IReadOnlyList<string>? related = null)
    {
        var entries = await sources.ListAsync(workspace, repository, snapshot.Commit, ct);
        var wanted = subjects.ToHashSet(StringComparer.Ordinal);
        List<SourceEntry> selected = [.. entries.Where(entry => entry.Kind == SourceEntryKind.File && wanted.Contains(entry.Path)),
            .. Related(entries, wanted, repository.Exclude, related ?? []), .. Documentation(entries, wanted, repository.Exclude)];
        List<EvidenceDocument> documents = [];
        await foreach (var (entry, bytes) in sources.ReadAsync(workspace, repository, selected, ct))
        {
            documents.Add(new EvidenceDocument(repository.Id, snapshot.Commit, entry.Path, wanted.Contains(entry.Path), Decode(bytes)));
        }

        return documents;
    }

    internal static IReadOnlyList<SourceEntry> Related(IReadOnlyList<SourceEntry> entries, IReadOnlySet<string> subjects, IReadOnlyList<string> exclude, IReadOnlyList<string> related)
    {
        var files = entries.Where(static entry => entry.Kind == SourceEntryKind.File).ToDictionary(static entry => entry.Path, StringComparer.Ordinal);
        return Limit(related.Where(path => !subjects.Contains(path)).Select(path => files.GetValueOrDefault(path)).OfType<SourceEntry>(), exclude);
    }

    /// <summary>What can explain the intention of the code.</summary>
    internal static IReadOnlyList<SourceEntry> Documentation(IReadOnlyList<SourceEntry> entries, IReadOnlySet<string> subjects, IReadOnlyList<string> exclude)
    {
        var paths = entries.Select(static entry => entry.Path).ToHashSet(StringComparer.Ordinal);
        return Limit(entries.Where(entry => entry.Kind == SourceEntryKind.File && !subjects.Contains(entry.Path) && IsDocumentation(entry.Path, paths)), exclude);
    }

    /// <summary>Excluded files are never sent, whatever they are.</summary>
    private static List<SourceEntry> Limit(IEnumerable<SourceEntry> entries, IReadOnlyList<string> exclude)
    {
        List<GlobPattern> excluded = [.. exclude.Select(static pattern => new GlobPattern(pattern))];
        List<SourceEntry> selected = [];
        long size = 0;
        foreach (var entry in entries.Where(entry => !excluded.Any(pattern => pattern.IsMatch(entry.Path))))
        {
            if (size + entry.Size <= MaxContextBytes)
            {
                size += entry.Size;
                selected.Add(entry);
            }
        }

        return selected;
    }

    private static string Decode(byte[] bytes) => Encoding.UTF8.GetString(bytes.AsSpan().StartsWith("\uFEFF"u8) ? bytes.AsSpan(3) : bytes).Replace("\r\n", "\n", StringComparison.Ordinal);

    /// <summary>A list of changes says what was, and a translation repeats another file: neither explains what the code is meant to do.</summary>
    private static bool IsDocumentation(string path, HashSet<string> paths) => path.EndsWith(".md", StringComparison.OrdinalIgnoreCase)
        && (!path.Contains('/', StringComparison.Ordinal) || path.StartsWith("docs/", StringComparison.OrdinalIgnoreCase))
        && !path[(path.LastIndexOf('/') + 1)..].StartsWith("CHANGELOG", StringComparison.OrdinalIgnoreCase)
        && !(Translation().Match(path) is { Success: true } match && paths.Contains(match.Groups[1].Value + match.Groups[2].Value));

    [GeneratedRegex(@"\A(.+)\.[a-z]{2}(?:-[A-Za-z]{2,4})?(\.md)\z", RegexOptions.NonBacktracking)]
    private static partial Regex Translation();

    private static string[] Split(string text) => text is [.. var body, '\n'] ? body.Split('\n') : text.Split('\n');
}
