using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using Levante.AuditMesh.Application;
using Levante.AuditMesh.Application.Notifications;
using Levante.AuditMesh.Application.Publishing;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Application.Webhooks;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Publishing;

namespace Levante.AuditMesh.Infrastructure.Integrations;

/// <summary>Sends a message as JSON, signed as Standard Webhooks describes it. The answer is not read.</summary>
internal sealed class NotificationClient(OutgoingHttp http, ISecretStore secrets, TimeProvider time) : INotificationChannel
{
    public async Task SendAsync(NotificationSettings target, Notification notification, CancellationToken ct)
    {
        var address = target.UrlRef is { } reference ? await ReadAsync(reference, ct) : target.Url!;
        if (target.UrlRef is null ? !NotificationAddress.IsValid(address) : !Uri.IsWellFormedUriString(address, UriKind.Absolute))
        {
            throw new PublishException(PublishFailure.Refused, "The address of the receiver is not a URL.");
        }

        var body = Encoding.UTF8.GetBytes(notification.Content);
        using var request = new HttpRequestMessage(HttpMethod.Post, address) { Content = new ByteArrayContent(body) };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        // The same id in every attempt: the receiver can drop a message it already has.
        var (id, timestamp) = (notification.Id.ToString(), time.GetUtcNow().ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture));
        request.Headers.Add(SignedMessage.IdHeader, id);
        request.Headers.Add(SignedMessage.TimeHeader, timestamp);
        if (target.SecretRef is { } key)
        {
            request.Headers.Add(SignedMessage.SignatureHeader, SignedMessage.Sign(await ReadAsync(key, ct), id, timestamp, body));
        }

        using var response = await http.SendAsync(request, ct);
    }

    private async Task<string> ReadAsync(SecretRef reference, CancellationToken ct) =>
        await secrets.FindAsync(reference, ct) is { Length: > 0 } value
            ? value
            : throw new PublishException(PublishFailure.Refused, $"The credential '{reference.Name}' is not available on the server.");
}
