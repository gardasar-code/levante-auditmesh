using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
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
public sealed class EvidenceSet(IReadOnlyList<EvidenceDocument> documents)
{
    public const int MaxContextBytes = 64 * 1024;

    public IReadOnlyList<EvidenceDocument> Documents { get; } = documents;

    /// <summary>
    /// The form for an agent: every line has its number, and values that look like credentials are removed. In a JSON string no
    /// text can end the document and continue as an instruction.
    /// </summary>
    public string Render(object? statement = null, object? analysis = null, object? alerts = null) => JsonSerializer.Serialize(
        new
        {
            statement,
            analysis,
            alerts,
            documents = Documents.Select(static item => new
            {
                item.Repository,
                item.Commit,
                item.Path,
                role = item.Subject ? "subject" : "context",
                text = string.Join('\n', Split(Redactor.Redact(item.Text)).Select(static (line, index) => $"{index + 1}\t{line}")),
            }),
        },
        AuditMeshJson.Options);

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

        // A qualified name is not written in the source, its last part is.
        if (claim.Symbol is { } symbol && !document.Text.Contains(symbol[(symbol.LastIndexOfAny(['.', '#', ':']) + 1)..], StringComparison.Ordinal))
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
    public static async Task<IReadOnlyList<EvidenceDocument>> ReadAsync(
        ISourceStore sources, WorkspaceId workspace, RepositorySettings repository, RunSnapshot snapshot, IReadOnlyCollection<string> subjects, CancellationToken ct)
    {
        var entries = await sources.ListAsync(workspace, repository, snapshot.Commit, ct);
        var wanted = subjects.ToHashSet(StringComparer.Ordinal);
        List<SourceEntry> selected = [.. entries.Where(entry => entry.Kind == SourceEntryKind.File && wanted.Contains(entry.Path))];
        long size = 0;
        foreach (var entry in entries.Where(entry => entry.Kind == SourceEntryKind.File && !wanted.Contains(entry.Path) && IsDocumentation(entry.Path)))
        {
            if ((size += entry.Size) > MaxContextBytes)
            {
                break;
            }

            selected.Add(entry);
        }

        List<EvidenceDocument> documents = [];
        await foreach (var (entry, bytes) in sources.ReadAsync(workspace, repository, selected, ct))
        {
            documents.Add(new EvidenceDocument(repository.Id, snapshot.Commit, entry.Path, wanted.Contains(entry.Path), Decode(bytes)));
        }

        return documents;
    }

    private static string Decode(byte[] bytes) => Encoding.UTF8.GetString(bytes.AsSpan().StartsWith("\uFEFF"u8) ? bytes.AsSpan(3) : bytes).Replace("\r\n", "\n", StringComparison.Ordinal);

    private static bool IsDocumentation(string path) => path.EndsWith(".md", StringComparison.OrdinalIgnoreCase)
        && (!path.Contains('/', StringComparison.Ordinal) || path.StartsWith("docs/", StringComparison.OrdinalIgnoreCase));

    private static string[] Split(string text) => text is [.. var body, '\n'] ? body.Split('\n') : text.Split('\n');
}
