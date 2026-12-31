using System.Threading.RateLimiting;
using Levante.AuditMesh.Application.Webhooks;
using Levante.AuditMesh.Domain;
using Microsoft.AspNetCore.Mvc;

namespace Levante.AuditMesh.Host.Api;

/// <summary>
/// The only place that a server outside has to reach. It has no token: the signature of every request is checked before anything is read
/// or written.
/// </summary>
internal static partial class WebhookEndpoints
{
    public const string Path = "/hooks";

    /// <summary>A push of many commits is large. What is larger is not needed.</summary>
    private const int MaxBytes = 2 * 1024 * 1024;

    private const int RequestsPerMinute = 120;

    public static void AddWebhooks(this IServiceCollection services) => services.AddScoped<WebhookReceiver>().AddRateLimiter(static limiter => limiter.AddPolicy(
        Path, static context => RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? string.Empty,
            static _ => new FixedWindowRateLimiterOptions { PermitLimit = RequestsPerMinute, Window = TimeSpan.FromMinutes(1) })));

    public static void MapWebhooks(this WebApplication app) => app.MapPost(Path + "/{workspace}/{webhook}", ReceiveAsync)
        .AllowAnonymous().RequireRateLimiting(Path).WithMetadata(new RequestSizeLimitAttribute(MaxBytes)).ExcludeFromDescription();

    private static async Task<IResult> ReceiveAsync(string workspace, string webhook, HttpRequest request, WebhookReceiver receiver, ILoggerFactory loggers, CancellationToken ct)
    {
        var logger = loggers.CreateLogger("Levante.AuditMesh.Host.Webhooks");
        if (await ReadAsync(request.Body, ct) is not { } body)
        {
            return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
        }

        // An address nobody has gets the same answer as a wrong signature.
        var known = WorkspaceId.TryParse(workspace, out var id) && WorkspaceId.TryParse(webhook, out _);
        var result = known
            ? await receiver.ReceiveAsync(id, webhook, name => request.Headers.TryGetValue(name, out var values) && values.Count == 1 ? values[0] : null, body, ct)
            : new WebhookResult(WebhookOutcome.Refused, "There is no such webhook, or it is switched off.");
        if (result.Outcome == WebhookOutcome.Refused)
        {
            // Only names that fit the rules get into the log.
            LogRefused(logger, known ? $"{workspace}/{webhook}" : "?", result.Reason);
            return Results.Unauthorized();
        }

        LogReceived(logger, webhook, result.Outcome, result.Reason, result.RunId);
        // A server switches a webhook off after several errors, so an event that is only not needed is not an error.
        return result.Outcome == WebhookOutcome.Invalid ? Results.BadRequest(result) : result.Outcome == WebhookOutcome.Started ? Results.Accepted(value: result) : Results.Ok(result);
    }

    private static async Task<ReadOnlyMemory<byte>?> ReadAsync(Stream body, CancellationToken ct)
    {
        using var copy = new MemoryStream();
        var buffer = new byte[16 * 1024];
        int count;
        while ((count = await body.ReadAsync(buffer, ct)) > 0)
        {
            if (copy.Length + count > MaxBytes)
            {
                return null;
            }

            copy.Write(buffer, 0, count);
        }

        return copy.ToArray();
    }

    [LoggerMessage(LogLevel.Warning, "Webhook {Webhook} refused: {Reason}")]
    private static partial void LogRefused(ILogger logger, string webhook, string reason);

    [LoggerMessage(LogLevel.Information, "Webhook {Webhook}: {Outcome}. {Reason} Audit {RunId}")]
    private static partial void LogReceived(ILogger logger, string webhook, WebhookOutcome outcome, string reason, Guid? runId);
}
