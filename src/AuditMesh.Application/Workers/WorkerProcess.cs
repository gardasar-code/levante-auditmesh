using Levante.AuditMesh.Application.Sources;

namespace Levante.AuditMesh.Application.Workers;

/// <summary>Why a process may not take work. It goes on looking and starts again by itself.</summary>
public enum WorkerProblem
{
    /// <summary>The database has another schema than this version expects, for example during an upgrade.</summary>
    SchemaDifferent,

    /// <summary>The evidence files are not those of this installation, or cannot be written.</summary>
    StorageDifferent,

    /// <summary>Leases compare moments, so a wrong clock would take work away from others.</summary>
    ClockWrong,
}

/// <summary>A process of the installation that takes work.</summary>
public sealed record WorkerProcess
{
    /// <summary>New with every start.</summary>
    public required Guid Id { get; init; }

    /// <summary>Machine and number of the process, as in the attempts of tasks.</summary>
    public required string Name { get; init; }

    public required string Version { get; init; }

    /// <summary>Tasks at the same time.</summary>
    public required int Slots { get; init; }

    /// <summary>Limits that belong to the whole installation. All processes have to agree about them.</summary>
    public required string Limits { get; init; }

    public required DateTimeOffset StartedAt { get; init; }

    public required DateTimeOffset SeenAt { get; init; }

    public WorkerProblem? Problem { get; init; }

    /// <summary>Null: not measured.</summary>
    public SourceCacheState? Cache { get; init; }
}

public interface IWorkerStore
{
    /// <summary>Says that the process lives, and forgets those that were not seen for a day.</summary>
    Task SaveAsync(WorkerProcess process, CancellationToken ct);

    Task RemoveAsync(Guid id, CancellationToken ct);

    Task<IReadOnlyList<WorkerProcess>> ListAsync(DateTimeOffset seenSince, CancellationToken ct);

    /// <returns>The clock of the database.</returns>
    Task<DateTimeOffset> ReadClockAsync(CancellationToken ct);

    /// <summary>The first process decides which files belong to the installation.</summary>
    /// <returns>The mark the installation has now.</returns>
    Task<Guid> AgreeOnStorageAsync(Guid mark, CancellationToken ct);

    /// <summary>For an operator who knows that the files were moved or are lost.</summary>
    Task ReplaceStorageAsync(Guid mark, CancellationToken ct);
}

/// <summary>A small file next to the evidence. Two processes with the same mark see the same files.</summary>
public interface IStorageMark
{
    /// <exception cref="IOException">The directory cannot be read or written.</exception>
    /// <exception cref="UnauthorizedAccessException">The same.</exception>
    Task<Guid> ReadOrCreateAsync(CancellationToken ct);
}
