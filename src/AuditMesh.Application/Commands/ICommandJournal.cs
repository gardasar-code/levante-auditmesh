using Levante.AuditMesh.Application.Access;

namespace Levante.AuditMesh.Application.Commands;

/// <summary>Remembers executed commands and the audit trail.</summary>
public interface ICommandJournal
{
    /// <summary>
    /// Runs the work in one transaction with the records made inside. Two calls with the same actor, command and key do not run
    /// at the same time.
    /// </summary>
    Task<T> InTransactionAsync<T>(CommandKey key, Func<CancellationToken, Task<T>> work, CancellationToken ct);

    /// <summary>Called inside the transaction.</summary>
    Task<CommandRecord?> FindAsync(CommandKey key, CancellationToken ct);

    /// <summary>Called inside the transaction.</summary>
    Task AddAsync(CommandRecord record, CancellationToken ct);

    Task AddAuditAsync(AuditEntry entry, CancellationToken ct);
}

public sealed record CommandKey(string Actor, string Command, string IdempotencyKey);

/// <param name="Key">Who did what.</param>
/// <param name="ContentHash">SHA-256 of the request: tells a repetition from a different request with the same key.</param>
/// <param name="ResultJson">The result, returned again on a repetition.</param>
public sealed record CommandRecord(CommandKey Key, string ContentHash, string ResultJson);

public enum AuditOutcome
{
    Accepted,
    Denied,

    /// <summary>Nothing was done: a person has to approve it.</summary>
    Waiting,
}

public sealed record AuditEntry
{
    public required DateTimeOffset At { get; init; }

    public required string Actor { get; init; }

    public required AccessChannel Channel { get; init; }

    public required string Command { get; init; }

    public required string Subject { get; init; }

    public required AuditOutcome Outcome { get; init; }

    public string? Detail { get; init; }

    /// <summary>What an accepted command has made.</summary>
    public Guid? Reference { get; init; }
}
