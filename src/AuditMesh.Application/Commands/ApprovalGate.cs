using System.Text.Json;
using System.Text.Json.Nodes;
using Levante.AuditMesh.Application.Access;
using Levante.AuditMesh.Application.Security;
using Levante.AuditMesh.Domain.Access;

namespace Levante.AuditMesh.Application.Commands;

/// <summary>Finds or writes the request for a command that needs a person.</summary>
public sealed class ApprovalGate(IApprovalStore store, TimeProvider time)
{
    /// <summary>A client that asks again and again must not bury the person.</summary>
    public const int MaxWaiting = 20;

    private static readonly TimeSpan Waiting = TimeSpan.FromHours(1);

    /// <summary>Called inside the transaction of the command.</summary>
    public async Task<(ApprovalRequest Request, bool IsNew)> RequestAsync<TCommand>(CommandKey key, string hash, TCommand command, CancellationToken ct)
        where TCommand : ICommand
    {
        if (command is not IApprovable approvable)
        {
            throw new AccessForbiddenException($"The command '{key.Command}' cannot be approved, so this caller cannot use it.");
        }

        if (await store.FindAsync(key, ct) is { } known)
        {
            return known.ContentHash == hash ? (known, false) : throw new IdempotencyConflictException();
        }

        if (await store.CountWaitingAsync(key.Actor, ct) >= MaxWaiting)
        {
            throw new InvalidCommandException($"{MaxWaiting} requests of this caller already wait for a person.");
        }

        var now = time.GetUtcNow();
        var created = new ApprovalRequest
        {
            Id = Guid.CreateVersion7(now),
            Workspace = approvable.Workspace,
            Requester = key.Actor,
            Command = key.Command,
            IdempotencyKey = key.IdempotencyKey,
            ContentHash = hash,
            Subject = command.Subject,
            Content = Describe(command),
            Right = approvable.Right,
            Status = ApprovalStatus.Waiting,
            RequestedAt = now,
            ExpiresAt = now + Waiting,
        };
        await store.AddAsync(created, ct);
        return (created, true);
    }

    public Task UseAsync(ApprovalRequest approved, Guid? reference, CancellationToken ct) =>
        store.ChangeAsync(approved with { Status = ApprovalStatus.Used, Reference = reference }, ApprovalStatus.Approved, ct);

    private static string Describe<TCommand>(TCommand command)
    {
        var node = JsonSerializer.SerializeToNode(command, AuditMeshJson.Options)!.AsObject();
        foreach (var name in (string[])["idempotencyKey", "subject", "workspace"])
        {
            node.Remove(name);
        }

        return Redact(node)!.ToJsonString(AuditMeshJson.Options);
    }

    private static JsonNode? Redact(JsonNode? node) => node switch
    {
        JsonObject item => new JsonObject(item.Where(static pair => pair.Value is not null).Select(static pair => KeyValuePair.Create(pair.Key, Redact(pair.Value)))),
        JsonArray list => new JsonArray([.. list.Select(Redact)]),
        JsonValue value when value.GetValueKind() == JsonValueKind.String => Redactor.Redact(value.GetValue<string>()),
        _ => node?.DeepClone(),
    };
}
