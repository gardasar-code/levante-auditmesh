using Levante.AuditMesh.Application.Commands;
using Microsoft.EntityFrameworkCore;

namespace Levante.AuditMesh.Persistence.Postgres;

internal sealed class PostgresCommandJournal(AuditMeshDbContext database, TimeProvider time) : ICommandJournal
{
    public Task<T> InTransactionAsync<T>(CommandKey key, Func<CancellationToken, Task<T>> work, CancellationToken ct) =>
        database.InTransactionAsync(
            async token =>
            {
                await database.LockAsync($"command/{key.Actor}/{key.Command}/{key.IdempotencyKey}", token);
                return await work(token);
            },
            ct);

    public async Task<CommandRecord?> FindAsync(CommandKey key, CancellationToken ct) =>
        await database.Commands.FirstOrDefaultAsync(
            row => row.Actor == key.Actor && row.Command == key.Command && row.IdempotencyKey == key.IdempotencyKey, ct) is { } row
            ? new CommandRecord(key, row.ContentHash, row.Result)
            : null;

    public Task AddAsync(CommandRecord record, CancellationToken ct)
    {
        database.Add(new ExecutedCommand
        {
            Actor = record.Key.Actor,
            Command = record.Key.Command,
            IdempotencyKey = record.Key.IdempotencyKey,
            ContentHash = record.ContentHash,
            Result = record.ResultJson,
            At = time.GetUtcNow(),
        });
        return database.SaveAsync(ct);
    }

    public Task AddAuditAsync(AuditEntry entry, CancellationToken ct)
    {
        database.Add(new AuditLogRow
        {
            At = entry.At,
            Actor = entry.Actor,
            Channel = entry.Channel,
            Command = entry.Command,
            Subject = entry.Subject,
            Outcome = entry.Outcome,
            Detail = entry.Detail,
            Reference = entry.Reference,
        });
        return database.SaveAsync(ct);
    }
}
