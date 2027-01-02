using System.Security.Cryptography;
using Levante.AuditMesh.Application.Access;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Access;
using Levante.AuditMesh.Domain.Findings;

namespace Levante.AuditMesh.Application.Artifacts;

/// <summary>Bytes addressed by their content.</summary>
public interface IArtifactFiles
{
    /// <summary>Saving the same content again does nothing.</summary>
    Task WriteAsync(WorkspaceId workspace, string sha256, ReadOnlyMemory<byte> content, CancellationToken ct);

    /// <returns>Null when there is no such file.</returns>
    Task<byte[]?> ReadAsync(WorkspaceId workspace, string sha256, CancellationToken ct);

    /// <summary>A file that does not exist counts as removed.</summary>
    /// <returns>False: it was written after the given moment and stays.</returns>
    bool Remove(WorkspaceId workspace, string sha256, DateTimeOffset writtenBefore);

    /// <returns>Free bytes where the files are. Null when it cannot be measured.</returns>
    long? MeasureFreeSpace();
}

public interface IArtifactStore
{
    /// <summary>For content that is already known the later expiry wins. Content that was removed exists again.</summary>
    Task AddAsync(EvidenceArtifact artifact, CancellationToken ct);

    Task<EvidenceArtifact?> FindAsync(WorkspaceId workspace, string sha256, CancellationToken ct);
}

/// <summary>The stored file does not have the content its address promises.</summary>
public sealed class DamagedArtifactException() : Exception("The stored artifact is damaged or missing.");

/// <summary>The file was removed after its retention.</summary>
public sealed class ExpiredArtifactException() : Exception("The file was removed when its retention ended.");

public sealed record ArtifactContent(EvidenceArtifact Artifact, byte[] Bytes);

public sealed class ArtifactService(IArtifactFiles files, IArtifactStore artifacts, RetentionOptions retention, TimeProvider time)
{
    /// <summary>Writes the file. The row has to be added in the transaction that refers to it.</summary>
    public async Task<EvidenceArtifact> SaveAsync(
        WorkspaceId workspace, IReadOnlyList<RepositoryId> repositories, string mediaType, Sensitivity sensitivity, ReadOnlyMemory<byte> content, CancellationToken ct)
    {
        var sha256 = Convert.ToHexStringLower(SHA256.HashData(content.Span));
        await files.WriteAsync(workspace, sha256, content, ct);
        var now = time.GetUtcNow();
        return new EvidenceArtifact
        {
            Workspace = workspace,
            Sha256 = sha256,
            Repositories = repositories,
            MediaType = mediaType,
            Size = content.Length,
            Sensitivity = sensitivity,
            CreatedAt = now,
            ExpiresAt = now.AddDays(sensitivity == Sensitivity.Exchange ? retention.ExchangeDays : retention.EvidenceDays),
        };
    }

    /// <summary>The file is opened only after the caller is allowed to see every repository it speaks about.</summary>
    public async Task<ArtifactContent> ReadAsync(AccessContext access, WorkspaceId workspace, string sha256, CancellationToken ct)
    {
        access.Demand(AccessRight.Read, workspace);
        var artifact = await artifacts.FindAsync(workspace, sha256, ct) ?? throw new ObjectNotFoundException();
        access.Demand(AccessRight.Read, workspace, artifact.Repositories);
        // Its address alone must not open it: there is one way to it, and that asks for more.
        return artifact.Sensitivity == Sensitivity.Exchange ? throw new ObjectNotFoundException() : await OpenAsync(artifact, ct);
    }

    /// <summary>What an agent was asked and what it answered: more than any other file of the audit, and not checked by anybody.</summary>
    public async Task<ArtifactContent> ReadExchangeAsync(AccessContext access, WorkspaceId workspace, string sha256, CancellationToken ct)
    {
        access.Demand(AccessRight.Administer, workspace);
        var artifact = await artifacts.FindAsync(workspace, sha256, ct) ?? throw new ObjectNotFoundException();
        access.Demand(AccessRight.Administer, workspace, artifact.Repositories);
        return await OpenAsync(artifact, ct);
    }

    private async Task<ArtifactContent> OpenAsync(EvidenceArtifact artifact, CancellationToken ct)
    {
        if (artifact.RemovedAt is not null)
        {
            throw new ExpiredArtifactException();
        }

        var bytes = await files.ReadAsync(artifact.Workspace, artifact.Sha256, ct);
        return bytes is not null && Convert.ToHexStringLower(SHA256.HashData(bytes)) == artifact.Sha256
            ? new ArtifactContent(artifact, bytes)
            : throw new DamagedArtifactException();
    }
}
