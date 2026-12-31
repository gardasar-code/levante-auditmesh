using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Domain;

namespace Levante.AuditMesh.Application.Sources;

/// <summary>
/// Read-only access to committed files. Everything after <see cref="AcquireAsync"/> names a commit, so the answers do not change when
/// the branch moves.
/// </summary>
public interface ISourceStore
{
    /// <summary>Copies the current head of the branch into the store and keeps it there.</summary>
    Task<SourceRevision> AcquireAsync(WorkspaceId workspace, RepositorySettings repository, CancellationToken ct);

    /// <summary>
    /// Copies one exact commit. It has to be a part of <paramref name="reference"/> in the source of the settings: a name of a commit alone
    /// would let a caller choose any object of the server.
    /// </summary>
    Task<SourceRevision> AcquireCommitAsync(WorkspaceId workspace, RepositorySettings repository, string reference, CommitSha commit, CancellationToken ct);

    /// <summary>The last common commit with the branch of the settings.</summary>
    Task<CommitSha?> FindCommonAsync(WorkspaceId workspace, RepositorySettings repository, CommitSha commit, CancellationToken ct);

    /// <returns>Null when <paramref name="commit"/> continues the baseline. Otherwise the reason to check everything.</returns>
    Task<string?> FindBaselineProblemAsync(
        WorkspaceId workspace, RepositorySettings repository, CommitSha baseline, CommitSha commit, CancellationToken ct);

    /// <summary>All entries of the commit, ordered by path.</summary>
    Task<IReadOnlyList<SourceEntry>> ListAsync(WorkspaceId workspace, RepositorySettings repository, CommitSha commit, CancellationToken ct);

    /// <summary>Paths that differ between two commits, removed ones included.</summary>
    Task<IReadOnlyList<string>> ListChangesAsync(
        WorkspaceId workspace, RepositorySettings repository, CommitSha baseline, CommitSha commit, CancellationToken ct);

    /// <summary>Contents in the order of <paramref name="entries"/>.</summary>
    IAsyncEnumerable<SourceContent> ReadAsync(
        WorkspaceId workspace, RepositorySettings repository, IReadOnlyList<SourceEntry> entries, CancellationToken ct);
}

public sealed record SourceRevision(string Ref, CommitSha Commit, CommitSha Tree);

public enum SourceEntryKind
{
    File,

    /// <summary>It is not followed.</summary>
    SymbolicLink,

    /// <summary>A link to a commit of another repository. It is not loaded.</summary>
    Submodule,
}

/// <param name="Path">Relative, with '/'.</param>
/// <param name="Kind">What the path is.</param>
/// <param name="ObjectId">Git id of the content.</param>
/// <param name="Size">Bytes. Zero for a submodule.</param>
public sealed record SourceEntry(string Path, SourceEntryKind Kind, string ObjectId, long Size);

public sealed record SourceContent(SourceEntry Entry, byte[] Bytes);

/// <summary>A source cannot be read. The message is safe to store and to show.</summary>
/// <param name="message">What happened.</param>
/// <param name="retryable">It can pass by itself. Otherwise an operator has to change something.</param>
public sealed class SourceException(string message, bool retryable) : Exception(message)
{
    public bool Retryable { get; } = retryable;
}
