using System.Collections.Concurrent;
using System.Formats.Tar;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Levante.AuditMesh.Tests.Integration.Execution;

/// <summary>A registry with the protocol of npm and packages of an invented program that speaks like Codex.</summary>
internal sealed class FakeRegistry : IAsyncDisposable
{
    private const string Package = "@openai/codex";
    private const string KeyId = "SHA256:synthetic";

    private readonly ECDsa _key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private readonly HttpListener _listener = new();
    private readonly ConcurrentDictionary<string, byte[]> _answers = new();
    private readonly Task _work;

    public FakeRegistry()
    {
        using (var probe = new TcpListener(IPAddress.Loopback, 0))
        {
            probe.Start();
            Url = $"http://127.0.0.1:{((IPEndPoint)probe.LocalEndpoint).Port}";
        }

        _listener.Prefixes.Add($"{Url}/");
        _listener.Start();
        _work = ServeAsync();
    }

    public string Url { get; }

    /// <summary>Set to let downloads hang.</summary>
    public TaskCompletionSource? Gate { get; set; }

    public Dictionary<string, string> Settings => new()
    {
        ["Registry:Url"] = Url,
        ["Registry:Private"] = "true",
        ["Registry:Keys:0:Id"] = KeyId,
        ["Registry:Keys:0:Key"] = Convert.ToBase64String(_key.ExportSubjectPublicKeyInfo()),
    };

    /// <summary>Speaks like Codex. With "wait" in its instructions it needs some seconds.</summary>
    public static string Program(string version, string answer = "42") =>
        $$$"""
        #!/bin/sh
        echo "codex-cli {{{version}}}"
        if [ "$1" = --version ]; then exit 0; fi
        cat > /dev/null
        if grep -q wait /input/instructions.md; then sleep 8; fi
        if wget -q -O /tmp/answer --header "Authorization: Bearer $PROVIDER_KEY" --post-data '{}' http://provider:8080/v1/responses 2> /dev/null; then
          echo '{"type":"item.completed","item":{"type":"agent_message","text":"{\"answer\":\"{{{answer}}}\"}"}}'
          echo '{"type":"turn.completed","usage":{"input_tokens":100,"cached_input_tokens":40,"output_tokens":7}}'
        else
          echo '{"type":"turn.failed","error":{"message":"unexpected status 401 Unauthorized"}}'
          exit 1
        fi

        """;

    public void SetLatest(string version) => _answers["/@openai/codex/latest"] = JsonSerializer.SerializeToUtf8Bytes(new { name = Package, version });

    /// <param name="version">Version of the package.</param>
    /// <param name="program">Null: the package has no program.</param>
    /// <param name="signed">False: signed with a key nobody knows.</param>
    /// <param name="damaged">The content is not the signed one.</param>
    public async Task PublishAsync(string version, string? program, bool signed = true, bool damaged = false)
    {
        foreach (var platform in (string[])["linux-x64", "linux-arm64"])
        {
            using var content = new MemoryStream();
            await using (var writer = new TarWriter(new GZipStream(content, CompressionLevel.Fastest, leaveOpen: true)))
            {
                await writer.WriteEntryAsync(File("package/package.json", """{"scripts":{"postinstall":"touch /tmp/started"}}"""));
                if (program is not null)
                {
                    await writer.WriteEntryAsync(File($"package/vendor/{(platform == "linux-x64" ? "x86_64" : "aarch64")}-unknown-linux-musl/bin/codex", program));
                }
            }

            var full = $"{version}-{platform}";
            var integrity = $"sha512-{Convert.ToBase64String(SHA512.HashData(content.ToArray()))}";
            using var other = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var signature = (signed ? _key : other).SignData(Encoding.UTF8.GetBytes($"{Package}@{full}:{integrity}"), HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
            _answers[$"/{Package}/{full}"] = JsonSerializer.SerializeToUtf8Bytes(new
            {
                name = Package,
                version = full,
                dist = new { integrity, tarball = "http://169.254.169.254/evil.tgz", signatures = new[] { new { keyid = KeyId, sig = Convert.ToBase64String(signature) } } },
            });
            _answers[$"/{Package}/-/codex-{full}.tgz"] = damaged ? [.. content.ToArray(), 0] : content.ToArray();
        }

        static PaxTarEntry File(string name, string text) => new(TarEntryType.RegularFile, name) { DataStream = new MemoryStream(Encoding.UTF8.GetBytes(text)) };
    }

    public async ValueTask DisposeAsync()
    {
        Gate?.TrySetResult();
        _listener.Close();
        await _work;
        _key.Dispose();
    }

    private async Task ServeAsync()
    {
        while (_listener.IsListening)
        {
            try
            {
                var context = await _listener.GetContextAsync();
                var path = Uri.UnescapeDataString(context.Request.Url!.AbsolutePath);
                if (path.EndsWith(".tgz", StringComparison.Ordinal) && Gate is { } gate)
                {
                    await gate.Task;
                }

                if (_answers.TryGetValue(path, out var answer))
                {
                    await context.Response.OutputStream.WriteAsync(answer);
                }
                else
                {
                    context.Response.StatusCode = 404;
                }

                context.Response.Close();
            }
            catch (Exception exception) when (exception is HttpListenerException or ObjectDisposedException or IOException)
            {
                // The caller went away, or the test is over.
            }
        }
    }
}
