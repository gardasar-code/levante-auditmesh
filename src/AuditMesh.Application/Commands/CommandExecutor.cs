using System.Security.Cryptography;
using System.Text.Json;
using Levante.AuditMesh.Application.Access;
using Levante.AuditMesh.Domain.Access;

namespace Levante.AuditMesh.Application.Commands;

/// <summary>The only way to change state: authorization, idempotency and audit trail are the same for every channel.</summary>
public sealed class CommandExecutor(ICommandJournal journal, ApprovalGate gate, TimeProvider time)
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
        var (executed, waiting) = await journal.InTransactionAsync(
            key,
            async token =>
            {
                if (await journal.FindAsync(key, token) is { } previous)
                {
                    return previous.ContentHash == hash
                        ? (JsonSerializer.Deserialize<TResult>(previous.ResultJson, AuditMeshJson.Options)!, (ApprovalRequest?)null)
                        : throw new IdempotencyConflictException();
                }

                var (approval, isNew) = access.NeedsApproval(TCommand.Name) ? await gate.RequestAsync(key, hash, command, token) : (null, false);
                if (approval is not null && approval.StatusAt(time.GetUtcNow()) != ApprovalStatus.Approved)
                {
                    if (isNew)
                    {
                        await journal.AddAuditAsync(Audit(AuditOutcome.Waiting), token);
                    }

                    return (default(TResult)!, approval);
                }

                var result = await handler(command, token);
                var reference = (result as ICommandResult)?.Reference;
                if (approval is not null)
                {
                    await gate.UseAsync(approval, reference, token);
                }

                await journal.AddAsync(new CommandRecord(key, hash, JsonSerializer.Serialize(result, AuditMeshJson.Options)), token);
                await journal.AddAuditAsync(Audit(AuditOutcome.Accepted, reference), token);
                return (result, null);
            },
            ct);
        if (waiting is null)
        {
            return executed;
        }

        // The request itself is saved by now.
        if (waiting.Status != ApprovalStatus.Refused)
        {
            throw new ApprovalRequiredException(waiting.Id, waiting.Workspace, waiting.StatusAt(time.GetUtcNow()) == ApprovalStatus.Expired, waiting.ExpiresAt);
        }

        await journal.AddAuditAsync(Audit(AuditOutcome.Denied), ct);
        throw new AccessForbiddenException($"A person refused this request. Do not ask for the same again.{(waiting.Reason is { } reason ? $" The reason: {reason}" : null)}");

        AuditEntry Audit(AuditOutcome outcome, Guid? reference = null) => new()
        {
            At = time.GetUtcNow(),
            Actor = access.Actor,
            Channel = access.Channel,
            Command = TCommand.Name,
            Subject = command.Subject,
            Outcome = outcome,
            Detail = command.Detail,
            Reference = reference,
        };
    }
}
