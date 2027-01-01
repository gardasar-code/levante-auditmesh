using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Levante.AuditMesh.Application;
using Levante.AuditMesh.Application.Context;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Domain.Runs;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Levante.AuditMesh.Infrastructure.Context;

/// <summary>
/// Talks to external MCP servers. A server is asked only for what an operator approved, and only while its description has the approved
/// digest. No capability of the client is offered: a server cannot ask for files, a model or a person.
/// </summary>
public sealed class McpContextGateway(ContextOptions options) : IContextGateway
{
    private const int MaxVersionLength = 100;

    public async Task<ContextOffer> DiscoverAsync(ContextServerSettings server, CancellationToken ct)
    {
        ContextOffer? found = null;
        var problem = await UseAsync(
            server, async (client, token) => found = new ContextOffer(VersionOf(client), [.. (await ListAsync(client, token)).Values.Select(static item => item.Capability)]), ct);
        return problem is null ? found! : throw new ContextException(problem.Reason!);
    }

    public async Task<IReadOnlyList<ContextAnswer>> AskAsync(ContextServerSettings server, IReadOnlyList<ContextQuestion> questions, CancellationToken ct)
    {
        List<ContextAnswer> answers = [];
        var problem = await UseAsync(
            server,
            async (client, token) =>
            {
                var version = VersionOf(client);
                if (server.Version is not null && server.Version != version)
                {
                    answers.AddRange(Enumerable.Repeat(new ContextAnswer(ContextStatus.Denied, "The server has another version than the approved one.", ServerVersion: version), questions.Count));
                    return;
                }

                var offered = await ListAsync(client, token);
                foreach (var question in questions)
                {
                    using var limited = CancellationTokenSource.CreateLinkedTokenSource(token);
                    limited.CancelAfter(TimeSpan.FromSeconds(server.TimeoutSeconds));
                    var started = Stopwatch.GetTimestamp();
                    using var activity = AuditTelemetry.StartQuestion(server.Id, question.Capability.Name);
                    ContextAnswer? answer = null;
                    try
                    {
                        answer = await AskAsync(client, offered, server, question, limited.Token);
                    }
                    catch (InvalidOperationException exception) when (exception.Message.Contains("input request", StringComparison.Ordinal))
                    {
                        // The library has no type of its own for it.
                        answer = new ContextAnswer(ContextStatus.Denied, "The server asks for a person or a model. Nobody answers during an audit.");
                    }
                    finally
                    {
                        AuditTelemetry.EndQuestion(activity, answer?.Status ?? ContextStatus.Unavailable, Stopwatch.GetElapsedTime(started));
                    }

                    answers.Add(answer with { ServerVersion = version, Duration = Stopwatch.GetElapsedTime(started) });
                }
            },
            ct);

        // After a failure the server is not asked again in this run.
        return [.. answers, .. Enumerable.Repeat(problem!, questions.Count - answers.Count)];
    }

    private static string? VersionOf(McpClient client) => client.ServerInfo?.Version is { } version ? version.Length > MaxVersionLength ? version[..MaxVersionLength] : version : null;

    private static async Task<ContextAnswer> AskAsync(
        McpClient client, Dictionary<string, (ContextCapability Capability, Tool? Tool)> offered, ContextServerSettings server, ContextQuestion question, CancellationToken ct)
    {
        if (!offered.TryGetValue(question.Capability.Name, out var found) || found.Capability.IsTool != question.Capability.Tool is not null)
        {
            return new ContextAnswer(ContextStatus.Denied, "The server does not offer it any more.");
        }

        if (found.Capability.Digest != question.Capability.Digest)
        {
            return new ContextAnswer(ContextStatus.Denied, "The description has changed since it was approved.");
        }

        if (!found.Capability.ReadOnly)
        {
            return new ContextAnswer(ContextStatus.Denied, "The tool is not marked as read-only.");
        }

        if (found.Tool is { } tool && !Fits(tool.InputSchema, question.Arguments))
        {
            return new ContextAnswer(ContextStatus.Denied, "The arguments in the settings do not fit the tool.");
        }

        var arguments = question.Arguments.ToDictionary(static item => item.Key, static item => (object?)item.Value);
        List<string?> texts;
        if (found.Tool is not null)
        {
            var result = await client.CallToolAsync(question.Capability.Name, arguments, cancellationToken: ct);
            if (result.IsError == true)
            {
                return new ContextAnswer(ContextStatus.Unavailable, "The tool reported an error.");
            }

            texts = [.. result.Content.Select(static item => (item as TextContentBlock)?.Text)];
        }
        else
        {
            texts = [.. (await client.ReadResourceAsync(question.Capability.Name, arguments!, cancellationToken: ct)).Contents.Select(static item => (item as TextResourceContents)?.Text)];
        }

        // A link or a file inside the answer is not followed and not stored.
        if (texts.Count == 0 || texts.Contains(null))
        {
            return new ContextAnswer(ContextStatus.Denied, "The answer is not plain text.");
        }

        var text = string.Join('\n', texts);
        return Encoding.UTF8.GetByteCount(text) > server.MaxResultBytes
            ? new ContextAnswer(ContextStatus.Denied, $"The answer is larger than {server.MaxResultBytes} bytes.")
            : new ContextAnswer(ContextStatus.Received, Text: text);
    }

    /// <returns>Null when the action was completed.</returns>
    private async Task<ContextAnswer?> UseAsync(ContextServerSettings server, Func<McpClient, CancellationToken, Task> action, CancellationToken ct)
    {
        var endpoint = new Uri(server.Url);
        var isPrivate = options.PrivateHosts.Contains(endpoint.Authority, StringComparer.OrdinalIgnoreCase);
        if (!isPrivate && !options.AllowedHosts.Contains(endpoint.Authority, StringComparer.OrdinalIgnoreCase))
        {
            return new ContextAnswer(ContextStatus.Denied, "The server is not in the list of allowed ones (Context:AllowedHosts).");
        }

        if (!isPrivate && endpoint.Scheme != Uri.UriSchemeHttps)
        {
            return new ContextAnswer(ContextStatus.Denied, "Only servers of the own network can use http (Context:PrivateHosts).");
        }

        string? token = null;
        if (server.CredentialsRef is { } reference)
        {
            // The name is a slug, it cannot contain a path.
            var file = options.SecretsDirectory is { } directory ? Path.Combine(directory, reference.Name) : null;
            if (!File.Exists(file))
            {
                return new ContextAnswer(ContextStatus.Unavailable, $"The credential '{reference.Name}' is not available on the server.");
            }

            token = (await File.ReadAllTextAsync(file, ct)).Trim();
        }

        var timeout = TimeSpan.FromSeconds(server.TimeoutSeconds);
        using var connection = new GuardedConnection(endpoint, isPrivate, token);
        using var http = new HttpClient(connection, disposeHandler: false) { Timeout = Timeout.InfiniteTimeSpan };
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct, connection.Stopped);
        try
        {
            await using var transport = new HttpClientTransport(
                new HttpClientTransportOptions
                {
                    Endpoint = endpoint,
                    // The older transport lets the server name another address.
                    TransportMode = HttpTransportMode.StreamableHttp,
                    EnableStandaloneGetStream = false,
                    ConnectionTimeout = timeout,
                    MaxReconnectionAttempts = 0,
                },
                http);
            using var connecting = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
            connecting.CancelAfter(timeout);
            await using var client = await McpClient.CreateAsync(
                transport,
                new McpClientOptions
                {
                    ClientInfo = new Implementation { Name = "auditmesh", Version = ProductInfo.Current.Version },
                    Capabilities = new ClientCapabilities(),
                    InitializationTimeout = timeout,
                },
                cancellationToken: connecting.Token);
            await action(client, stop.Token);
            return null;
        }
#pragma warning disable CA1031 // A server that is not trusted can cause any error in the library. All of them mean: no answer.
        catch (Exception exception) when (!ct.IsCancellationRequested)
#pragma warning restore CA1031
        {
            return connection.Refusal ?? new ContextAnswer(
                ContextStatus.Unavailable, exception is OperationCanceledException or TimeoutException ? "The server did not answer in time." : "The server cannot be reached or does not follow the protocol.");
        }
    }

    private static async Task<Dictionary<string, (ContextCapability Capability, Tool? Tool)>> ListAsync(McpClient client, CancellationToken ct)
    {
        Dictionary<string, (ContextCapability, Tool?)> found = [];
        if (client.ServerCapabilities.Tools is not null)
        {
            foreach (var tool in (await client.ListToolsAsync(cancellationToken: ct)).Select(static item => item.ProtocolTool))
            {
                found[tool.Name] = (
                    new ContextCapability(tool.Name, true, tool.Annotations is { ReadOnlyHint: true, DestructiveHint: not true }, Digest(tool), tool.Description), tool);
            }
        }

        if (client.ServerCapabilities.Resources is not null)
        {
            foreach (var resource in (await client.ListResourceTemplatesAsync(cancellationToken: ct)).Select(static item => item.ProtocolResourceTemplate))
            {
                found[resource.UriTemplate] = (new ContextCapability(resource.UriTemplate, false, true, Digest(resource), resource.Description), null);
            }
        }

        return found;
    }

    private static bool Fits(JsonElement schema, IReadOnlyDictionary<string, string> arguments)
    {
        HashSet<string> known = schema.TryGetProperty("properties", out var properties) ? [.. properties.EnumerateObject().Select(static item => item.Name)] : [];
        return arguments.Keys.All(known.Contains)
            && (!schema.TryGetProperty("required", out var required) || required.EnumerateArray().All(item => arguments.ContainsKey(item.GetString()!)));
    }

    /// <summary>Covers name, texts, schemas and hints. The order of the keys does not matter.</summary>
    private static string Digest<T>(T description) => Convert.ToHexStringLower(
        SHA256.HashData(Encoding.UTF8.GetBytes(Sort(JsonSerializer.SerializeToNode(description, McpJsonUtilities.DefaultOptions))?.ToJsonString() ?? string.Empty)));

    private static JsonNode? Sort(JsonNode? node) => node switch
    {
        JsonObject item => new JsonObject(item.OrderBy(static pair => pair.Key, StringComparer.Ordinal).Select(static pair => KeyValuePair.Create(pair.Key, Sort(pair.Value)))),
        JsonArray list => new JsonArray([.. list.Select(Sort)]),
        _ => node?.DeepClone(),
    };
}
