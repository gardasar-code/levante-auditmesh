using System.Security.Cryptography;
using System.Text.Json;
using Levante.AuditMesh.Application.Access;

namespace Levante.AuditMesh.Application.Commands;

/// <summary>The only way to change state: authorization, idempotency and audit trail are the same for every channel.</summary>
public sealed class CommandExecutor(ICommandJournal journal, TimeProvider time)
{
    private const int MaxKeyLength = 200;

    public async Task<TResult> ExecuteAsync<TCommand, TResult>(
        AccessContext access,
        TCommand command,
        Func<TCommand, CancellationToken, Task<TResult>> handler,
        CancellationToken ct)
        where TCommand : ICommand
    {
        if (string.IsNullOrWhiteSpace(command.IdempotencyKey) || command.IdempotencyKey.Length > MaxKeyLength
            || command.IdempotencyKey.Any(char.IsControl))
        {
            throw new InvalidCommandException($"An idempotency key of 1 to {MaxKeyLength} printable characters is required.");
        }

        try
        {
            command.Authorize(access);
            if (!access.MayRun(TCommand.Name))
            {
                throw new AccessForbiddenException($"The command '{TCommand.Name}' is not granted to this caller.");
            }
        }
        catch (Exception exception) when (exception is ObjectNotFoundException or AccessForbiddenException)
        {
            await journal.AddAuditAsync(Audit(AuditOutcome.Denied), ct);
            throw;
        }

        var key = new CommandKey(access.Actor, TCommand.Name, command.IdempotencyKey);
        var hash = Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(command, AuditMeshJson.Options)));
        return await journal.InTransactionAsync(
            key,
            async token =>
            {
                if (await journal.FindAsync(key, token) is { } previous)
                {
                    return previous.ContentHash == hash
                        ? JsonSerializer.Deserialize<TResult>(previous.ResultJson, AuditMeshJson.Options)!
                        : throw new IdempotencyConflictException();
                }

                var result = await handler(command, token);
                await journal.AddAsync(new CommandRecord(key, hash, JsonSerializer.Serialize(result, AuditMeshJson.Options)), token);
                await journal.AddAuditAsync(Audit(AuditOutcome.Accepted), token);
                return result;
            },
            ct);

        AuditEntry Audit(AuditOutcome outcome) => new()
        {
            At = time.GetUtcNow(),
            Actor = access.Actor,
            Channel = access.Channel,
            Command = TCommand.Name,
            Subject = command.Subject,
            Outcome = outcome,
        };
    }
}
