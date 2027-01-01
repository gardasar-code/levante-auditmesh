using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Levante.AuditMesh.Application;
using Levante.AuditMesh.Application.Publishing;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Infrastructure.Integrations;

namespace Levante.AuditMesh.Infrastructure.Publishing;

/// <summary>Requests to GitHub and GitLab. An answer is data: only a few fields are read, and none of its texts gets into a message.</summary>
internal sealed class ProjectClient(OutgoingHttp http, ISecretStore secrets)
{
    /// <summary>A page of issues with the longest texts fits.</summary>
    private const int MaxResponseBytes = 32 * 1024 * 1024;

    private static readonly JsonSerializerOptions Format = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        RespectNullableAnnotations = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static string Describe(IProjectAddress target) => $"{target.Kind}:{new Uri(AddressOf(target)).Authority}/{target.Project}".ToLowerInvariant();

    /// <summary>Also tells apart two servers behind one host.</summary>
    public static string DescribeAddress(IProjectAddress target)
    {
        var address = new Uri(AddressOf(target));
        return $"{target.Kind}:{(address.Scheme == Uri.UriSchemeHttps ? string.Empty : "http://")}{address.Authority}{address.AbsolutePath.TrimEnd('/')}:{target.Project}".ToLowerInvariant();
    }

    public async Task<T> SendAsync<T>(IProjectAddress target, HttpMethod method, string path, object? body, CancellationToken ct)
    {
        using var response = await SendAsync(target, method, path, body, ct);
        try
        {
            await response.Content.LoadIntoBufferAsync(MaxResponseBytes, ct);
            return await response.Content.ReadFromJsonAsync<T>(Format, ct) ?? throw new JsonException();
        }
        catch (HttpRequestException exception) when (exception.HttpRequestError == HttpRequestError.ConfigurationLimitExceeded)
        {
            throw new PublishException(PublishFailure.Refused, "The answer of the server is too large.");
        }
        catch (HttpRequestException)
        {
            throw new PublishException(PublishFailure.Unavailable, "The server broke off its answer.");
        }
        catch (Exception exception) when (exception is JsonException or NotSupportedException)
        {
            throw new PublishException(PublishFailure.Refused, "The answer is not the one of this kind of tracker. Check the address.");
        }
    }

    /// <returns>Null: there is nothing at this address.</returns>
    public async Task<T?> FindAsync<T>(IProjectAddress target, string path, CancellationToken ct)
        where T : class
    {
        try
        {
            return await SendAsync<T>(target, HttpMethod.Get, path, null, ct);
        }
        catch (PublishException exception) when (exception.Failure == PublishFailure.Missing)
        {
            return null;
        }
    }

    public async Task DeleteAsync(IProjectAddress target, string path, CancellationToken ct) => (await SendAsync(target, HttpMethod.Delete, path, null, ct)).Dispose();

    /// <summary>The address is shown to people as a link.</summary>
    public static string CheckUrl(string url) => Uri.TryCreate(url, UriKind.Absolute, out var address) && address is { Scheme: "https" or "http", UserInfo: "" }
        ? address.AbsoluteUri
        : throw new PublishException(PublishFailure.Refused, "The tracker answered with an address that is not a link.");

    private static string AddressOf(IProjectAddress target) => target.ApiUrl ?? (target.Kind == PublishKind.GitHub ? "https://api.github.com" : "https://gitlab.com/api/v4");

    private async Task<HttpResponseMessage> SendAsync(IProjectAddress target, HttpMethod method, string path, object? body, CancellationToken ct)
    {
        var reference = target.CredentialsRef!.Value;
        if (await secrets.FindAsync(reference, ct) is not { Length: > 0 } token || token.Any(static symbol => char.IsWhiteSpace(symbol) || char.IsControl(symbol)))
        {
            throw new PublishException(PublishFailure.Refused, $"The credential '{reference.Name}' is not available on the server, or it is not one line.");
        }

        using var request = new HttpRequestMessage(method, $"{AddressOf(target).TrimEnd('/')}/{path}") { Content = body is null ? null : JsonContent.Create(body, options: Format) };
        request.Headers.UserAgent.Add(new ProductInfoHeaderValue("Levante.AuditMesh", null));
        if (target.Kind == PublishKind.GitHub)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
            request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
        }
        else
        {
            request.Headers.Add("PRIVATE-TOKEN", token);
        }

        return await http.SendAsync(request, ct);
    }
}
