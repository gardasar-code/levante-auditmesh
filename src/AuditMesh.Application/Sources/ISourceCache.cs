namespace Levante.AuditMesh.Application.Sources;

/// <param name="Mirrors">Copies of repositories.</param>
/// <param name="Bytes">Their size.</param>
/// <param name="FreeBytes">Free space where they are. Null: not known.</param>
public sealed record SourceCacheState(int Mirrors, long Bytes, long? FreeBytes);

/// <summary>The copies of repositories this process reads from. Every process can have its own.</summary>
public interface ISourceCache
{
    SourceCacheState Measure(CancellationToken ct);

    /// <summary>Removes the mirrors nobody has used since the given moment. One that is in use stays.</summary>
    /// <returns>Number of removed mirrors.</returns>
    /// <exception cref="IOException">Something could not be removed. Everything else was.</exception>
    int RemoveUnused(DateTimeOffset before, CancellationToken ct);
}
