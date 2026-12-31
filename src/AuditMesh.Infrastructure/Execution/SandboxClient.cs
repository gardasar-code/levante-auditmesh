using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Levante.AuditMesh.Application.Agents;
using Levante.AuditMesh.Sandbox;

namespace Levante.AuditMesh.Infrastructure.Execution;

public sealed record SandboxOptions
{
    /// <summary>Address of the executor. Null: there is none, and nothing that needs a sandbox can run.</summary>
    public Uri? Url { get; init; }

    /// <summary>File with the token of the Host.</summary>
    public string? TokenFile { get; init; }
}

/// <summary>Asks the executor to run a recipe. It can name the recipe and send files, nothing else.</summary>
public sealed class SandboxClient(SandboxOptions options) : IAgentVersions, IDisposable
{
    private static readonly TimeSpan ChangeTimeout = TimeSpan.FromSeconds(15);

    private readonly HttpClient _http = new(new SocketsHttpHandler { UseProxy = false, AllowAutoRedirect = false, UseCookies = false }) { Timeout = Timeout.InfiniteTimeSpan };

    /// <summary>Null: the executor has no such recipe.</summary>
    /// <exception cref="SandboxException">The executor did not answer.</exception>
    public async Task<RecipeState?> FindRecipeAsync(string recipe, CancellationToken ct)
    {
        using var request = await CreateAsync(HttpMethod.Get, $"v1/recipes/{Uri.EscapeDataString(recipe)}", ct);
        using var response = await SendAsync(request, ct);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        await RequireSuccessAsync(response, ct);
        return await response.Content.ReadFromJsonAsync<RecipeState>(SandboxJson.Options, ct);
    }

    /// <summary>Stop reading or cancel to stop the job. The last event is always <see cref="SandboxEvent.Finished"/>.</summary>
    /// <param name="id">Name of the job.</param>
    /// <param name="recipe">Name of the recipe.</param>
    /// <param name="files">Files for the sandbox.</param>
    /// <param name="ct">Stops the job.</param>
    /// <param name="series">Jobs with the same value use the same version of the program.</param>
    /// <exception cref="SandboxException">The job was refused or the connection broke.</exception>
    public async IAsyncEnumerable<SandboxEvent> RunAsync(Guid id, string recipe, IReadOnlyCollection<InputFile> files, [EnumeratorCancellation] CancellationToken ct, Guid? series = null)
    {
        await using var archive = await InputArchive.CreateAsync(files, ct);
        using var request = await CreateAsync(HttpMethod.Put, $"v1/recipes/{Uri.EscapeDataString(recipe)}/jobs/{id}{(series is null ? "" : $"?series={series}")}", ct);
        request.Content = new StreamContent(archive) { Headers = { ContentType = new MediaTypeHeaderValue("application/x-tar") } };
        using var response = await SendAsync(request, ct);
        await RequireSuccessAsync(response, ct);
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(ct));
        while (true)
        {
            SandboxEvent? item;
            try
            {
                item = await reader.ReadLineAsync(ct) is { } line ? JsonSerializer.Deserialize<SandboxEvent>(line, SandboxJson.Options) : null;
            }
            catch (Exception exception) when (exception is IOException or HttpRequestException or JsonException)
            {
                throw new SandboxException(SandboxFailure.Interrupted, "The connection to the executor broke.", exception);
            }

            yield return item ?? throw new SandboxException(SandboxFailure.Interrupted, "The executor stopped before the job ended.");
            if (item is SandboxEvent.Finished)
            {
                yield break;
            }
        }
    }

    public Task UpdateAsync(string provider, string? version, CancellationToken ct) => ChangeAsync(provider, "update", JsonContent.Create(new UpdateRequest(version), options: SandboxJson.Options), ct);

    public Task RollBackAsync(string provider, CancellationToken ct) => ChangeAsync(provider, "rollback", null, ct);

    public void Dispose() => _http.Dispose();

    private async Task ChangeAsync(string provider, string action, HttpContent? content, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(ChangeTimeout);
        try
        {
            using var request = await CreateAsync(HttpMethod.Post, $"v1/recipes/{Uri.EscapeDataString(provider)}/{action}", timeout.Token);
            request.Content = content;
            using var response = await SendAsync(request, timeout.Token);
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                throw new AgentVersionException("The executor does not manage versions of this agent.");
            }

            await RequireSuccessAsync(response, timeout.Token);
        }
        catch (SandboxException exception)
        {
            throw new AgentVersionException(exception.Message, exception);
        }
        catch (OperationCanceledException exception) when (!ct.IsCancellationRequested)
        {
            throw new AgentVersionException("The executor did not answer in time.", exception);
        }
    }

    private async Task<HttpRequestMessage> CreateAsync(HttpMethod method, string path, CancellationToken ct)
    {
        if (options is not { Url: { } url, TokenFile: { } file })
        {
            throw new SandboxException(SandboxFailure.Unavailable, "The executor is not configured.");
        }

        try
        {
            return new HttpRequestMessage(method, new Uri(url, path))
            {
                Headers = { Authorization = new AuthenticationHeaderValue("Bearer", (await File.ReadAllTextAsync(file, ct)).Trim()) },
            };
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new SandboxException(SandboxFailure.Unavailable, "The token of the executor cannot be read.", exception);
        }
    }

    private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        try
        {
            return await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        }
        catch (HttpRequestException exception)
        {
            throw new SandboxException(SandboxFailure.Stopped, "The executor is not available.", exception);
        }
    }

    private static async Task RequireSuccessAsync(HttpResponseMessage response, CancellationToken ct)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }

        var reason = response.Content.Headers.ContentType?.MediaType == "application/problem+json"
            ? (await response.Content.ReadFromJsonAsync<JsonElement>(ct)).TryGetProperty("detail", out var detail) ? detail.GetString() : null
            : null;
        throw new SandboxException(
            response.StatusCode switch
            {
                HttpStatusCode.TooManyRequests or HttpStatusCode.Conflict => SandboxFailure.Busy,
                HttpStatusCode.ServiceUnavailable when response.Headers.RetryAfter is not null => SandboxFailure.Stopped,
                HttpStatusCode.BadRequest or HttpStatusCode.RequestEntityTooLarge => SandboxFailure.InvalidInput,
                _ => SandboxFailure.Unavailable,
            },
            reason ?? $"The executor answered {(int)response.StatusCode}.");
    }
}

public enum SandboxFailure
{
    /// <summary>No executor, no isolation, no recipe or no right to use it. The job must not run in another way.</summary>
    Unavailable,

    /// <summary>The executor or its engine does not answer or is still starting. Later it can work.</summary>
    Stopped,

    /// <summary>All places are taken. Later it can work.</summary>
    Busy,

    InvalidInput,

    /// <summary>The job started, and its end is not known. It is stopped by the executor.</summary>
    Interrupted,
}

public sealed class SandboxException(SandboxFailure failure, string message, Exception? inner = null) : InvalidOperationException(message, inner)
{
    public SandboxFailure Failure { get; } = failure;
}
