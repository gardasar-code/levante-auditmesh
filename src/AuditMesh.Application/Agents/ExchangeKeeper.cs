using System.Text.Json;
using Levante.AuditMesh.Application.Artifacts;
using Levante.AuditMesh.Application.Security;
using Levante.AuditMesh.Domain.Agents;
using Levante.AuditMesh.Domain.Findings;
using Levante.AuditMesh.Domain.Runs;

namespace Levante.AuditMesh.Application.Agents;

/// <summary>What one call sent to an agent and what came back, without values that look like credentials (ADR-039).</summary>
/// <param name="Call">Id of the call.</param>
/// <param name="Instructions">Written by AuditMesh.</param>
/// <param name="Evidence">The part of the question with texts of the audited repositories.</param>
/// <param name="Answer">As it came, also when it could not be used. Null: there was none.</param>
public sealed record AgentExchange(Guid Call, string Instructions, string Evidence, string? Answer)
{
    public const string MediaType = "application/vnd.auditmesh.exchange+json";
}

/// <summary>Keeps questions and answers for administrators when the installation asks for it.</summary>
public sealed class ExchangeKeeper(ArtifactService files, IArtifactStore artifacts, RetentionOptions retention)
{
    /// <summary>It only helps to understand a call, so a full disk or a lost database never changes what the audit does.</summary>
    /// <returns>The address of the file. Null: nothing was kept.</returns>
    public async Task<string?> KeepAsync(AuditRun run, AgentRequest request, string? answer, CancellationToken ct)
    {
        if (!retention.KeepsExchanges)
        {
            return null;
        }

        try
        {
            var exchange = new AgentExchange(
                request.Id, Redactor.Redact(request.Instructions.Text), Redactor.Redact(request.Evidence), answer is null ? null : Redactor.Redact(answer));
            var file = await files.SaveAsync(
                run.Workspace, run.Repositories, AgentExchange.MediaType, Sensitivity.Exchange, JsonSerializer.SerializeToUtf8Bytes(exchange, AuditMeshJson.Options), ct);
            await artifacts.AddAsync(file, ct);
            return file.Sha256;
        }
        catch (Exception exception)
        {
            AuditTelemetry.ExchangeLost(exception);
            return null;
        }
    }
}
