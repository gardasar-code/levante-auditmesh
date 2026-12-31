using System.Buffers.Text;
using System.Formats.Tar;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Levante.AuditMesh.Sandbox;

namespace Levante.AuditMesh.Executor;

internal sealed record RegistryOptions
{
    public Uri Url { get; init; } = new("https://registry.npmjs.org");

    /// <summary>A mirror in the own network: a private address and plain http are allowed. The signatures still have to be the ones of the keys below.</summary>
    public bool Private { get; init; }

    /// <summary>Keys that sign packages. Empty: the key of npm.</summary>
    public RegistryKey[] Keys { get; init; } = [];

    /// <summary>From https://registry.npmjs.org/-/npm/v1/keys on 31 December 2026. It is a part of the program: the registry must not name its own key.</summary>
    internal static RegistryKey Npm { get; } = new()
    {
        Id = "SHA256:DhQ8wR5APBvFHLF/+Tc+AYvPOdTpcIDqOhxsBHRwC7U",
        Key = "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEY6Ya7W++7aUPzvMTrezH6Ycx3c+HOKYCcNGybJZSCJq/fd7Qa8uuAKtdIkUQtQiEKERhAmE5lMMJhP8OkDOa2g==",
    };

    public IEnumerable<string> Validate()
    {
        if (Url is not { IsAbsoluteUri: true, Query: "", UserInfo: "" } || !(Url.Scheme == Uri.UriSchemeHttps || (Private && Url.Scheme == Uri.UriSchemeHttp)))
        {
            yield return "Url is https://host.";
        }

        if (Keys.Any(static key => key.Id.Length == 0 || !key.IsValid()))
        {
            yield return "Keys need an Id and a public key (P-256, base64).";
        }
    }
}

internal sealed record RegistryKey
{
    public string Id { get; init; } = string.Empty;

    /// <summary>SubjectPublicKeyInfo in base64.</summary>
    public string Key { get; init; } = string.Empty;

    public bool IsValid()
    {
        try
        {
            using var key = Create();
            return key.KeySize == 256;
        }
        catch (Exception exception) when (exception is CryptographicException or FormatException)
        {
            return false;
        }
    }

    public ECDsa Create()
    {
        var key = ECDsa.Create();
        key.ImportSubjectPublicKeyInfo(Convert.FromBase64String(Key), out _);
        return key;
    }
}

/// <summary>Reads packages of a registry with the protocol of npm. No script of a package is ever started.</summary>
internal sealed class PackageRegistry : IDisposable
{
    private const int MaxDescription = 4 * 1024 * 1024;
    private const long MaxPackage = 1024L * 1024 * 1024;
    private const long MaxProgram = 2048L * 1024 * 1024;

    private static readonly TimeSpan DescriptionTimeout = TimeSpan.FromSeconds(30);

    private readonly Uri _url;
    private readonly RegistryKey[] _keys;
    private readonly HttpClient _http;

    public PackageRegistry(ExecutorOptions options)
    {
        var registry = options.Registry;
        _url = new Uri(registry.Url.AbsoluteUri.TrimEnd('/') + '/');
        _keys = registry.Keys.Length == 0 ? [RegistryOptions.Npm] : registry.Keys;
        _http = new HttpClient(new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseProxy = false,
            UseCookies = false,
            ConnectCallback = (context, ct) => GuardedSocket.ConnectAsync(context.DnsEndPoint, registry.Private, ct),
        })
        { Timeout = Timeout.InfiniteTimeSpan };
    }

    /// <summary>The version with the tag "latest". Only a hint: whether it is genuine is shown by <see cref="FindAsync"/>.</summary>
    public async Task<string?> FindLatestAsync(string package, CancellationToken ct) => Text(await DescribeAsync(package, "latest", ct), "version");

    /// <summary>The hash of a package, signed by the registry.</summary>
    /// <exception cref="UpdateException">There is no such version, or its description cannot be trusted.</exception>
    public async Task<string> FindAsync(string package, string version, CancellationToken ct) => Verify(await DescribeAsync(package, version, ct), package, version, _keys);

    internal static string Verify(JsonElement description, string package, string version, IReadOnlyCollection<RegistryKey> keys)
    {
        if (Text(description, "name") != package || Text(description, "version") != version || !description.TryGetProperty("dist", out var dist)
            || Text(dist, "integrity") is not { } integrity || !integrity.StartsWith("sha512-", StringComparison.Ordinal) || !Base64.IsValid(integrity.AsSpan("sha512-".Length)))
        {
            throw new UpdateException("The registry described another package or no hash.");
        }

        var message = Encoding.UTF8.GetBytes($"{package}@{version}:{integrity}");
        return dist.TryGetProperty("signatures", out var signatures) && signatures.ValueKind == JsonValueKind.Array && signatures.EnumerateArray().Any(item => IsSigned(item, message, keys))
            ? integrity
            : throw new UpdateException("The package is not signed with a known key.");
    }

    /// <summary>The address is made here: the one in the description could lead somewhere else.</summary>
    /// <exception cref="UpdateException">The content is not the signed one.</exception>
    public async Task DownloadAsync(string package, string version, string integrity, string file, CancellationToken ct)
    {
        using var response = await SendAsync($"{package}/-/{package[(package.IndexOf('/', StringComparison.Ordinal) + 1)..]}-{version}.tgz", ct);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA512);
        await using var target = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        await using var source = await response.Content.ReadAsStreamAsync(ct);
        var buffer = new byte[128 * 1024];
        var left = MaxPackage;
        while (await source.ReadAsync(buffer, ct) is > 0 and var count)
        {
            left -= count;
            if (left < 0)
            {
                throw new UpdateException("The package is too large.");
            }

            hash.AppendData(buffer, 0, count);
            await target.WriteAsync(buffer.AsMemory(0, count), ct);
        }

        if ($"sha512-{Convert.ToBase64String(hash.GetHashAndReset())}" != integrity)
        {
            throw new UpdateException("The package has another content than the signed one.");
        }
    }

    /// <summary>Takes one file out of a package and writes an archive with nothing else in it.</summary>
    /// <exception cref="UpdateException">The program is missing or there twice.</exception>
    public static async Task ExtractAsync(string package, Predicate<string> isProgram, string name, string archive, CancellationToken ct)
    {
        var program = $"{archive}.program";
        var found = false;
        try
        {
            await using (var file = File.OpenRead(package))
            await using (var plain = new GZipStream(file, CompressionMode.Decompress))
            await using (var reader = new TarReader(plain))
            {
                while (await reader.GetNextEntryAsync(copyData: false, ct) is { } entry)
                {
                    if (!isProgram(entry.Name))
                    {
                        continue;
                    }

                    if (found || entry.EntryType is not (TarEntryType.RegularFile or TarEntryType.V7RegularFile) || entry.DataStream is not { } data || entry.Length > MaxProgram)
                    {
                        throw new UpdateException("The package has another form than expected.");
                    }

                    found = true;
                    await using var target = new FileStream(program, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                    await data.CopyToAsync(target, ct);
                }
            }

            if (!found)
            {
                throw new UpdateException("The package does not have the program.");
            }

            await using var content = File.OpenRead(program);
            await using var result = new FileStream(archive, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            await using var writer = new TarWriter(result);
            await writer.WriteEntryAsync(new PaxTarEntry(TarEntryType.RegularFile, name)
            {
                Mode = UnixFileMode.UserRead | UnixFileMode.GroupRead | UnixFileMode.OtherRead | UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute,
                DataStream = content,
            }, ct);
        }
        catch (Exception exception) when (exception is InvalidDataException or EndOfStreamException or FormatException)
        {
            throw new UpdateException("The package is damaged.", exception);
        }
        finally
        {
            File.Delete(program);
        }
    }

    public void Dispose() => _http.Dispose();

    private static string? Text(JsonElement item, string name) =>
        item.ValueKind == JsonValueKind.Object && item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static bool IsSigned(JsonElement signature, byte[] message, IReadOnlyCollection<RegistryKey> keys)
    {
        if (Text(signature, "sig") is not { } value || !Base64.IsValid(value) || keys.FirstOrDefault(key => key.Id == Text(signature, "keyid")) is not { } known)
        {
            return false;
        }

        using var key = known.Create();
        return key.VerifyData(message, Convert.FromBase64String(value), HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
    }

    private async Task<JsonElement> DescribeAsync(string package, string version, CancellationToken ct)
    {
        using var limited = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limited.CancelAfter(DescriptionTimeout);
        try
        {
            using var response = await SendAsync($"{package.Replace("/", "%2f", StringComparison.Ordinal)}/{version}", limited.Token);
            await response.Content.LoadIntoBufferAsync(MaxDescription, limited.Token);
            return JsonElement.Parse(await response.Content.ReadAsByteArrayAsync(limited.Token));
        }
        catch (Exception exception) when (exception is JsonException or HttpRequestException || (exception is OperationCanceledException && !ct.IsCancellationRequested))
        {
            throw new UpdateException("The registry gave no usable description.", exception);
        }
    }

    private async Task<HttpResponseMessage> SendAsync(string path, CancellationToken ct)
    {
        HttpResponseMessage response;
        try
        {
            response = await _http.GetAsync(new Uri(_url, path), HttpCompletionOption.ResponseHeadersRead, ct);
        }
        catch (Exception exception) when (exception is HttpRequestException or AddressRefusedException)
        {
            throw new UpdateException("The registry is not available.", exception);
        }

        if (response.IsSuccessStatusCode)
        {
            return response;
        }

        using (response)
        {
            throw new UpdateException($"The registry answered {(int)response.StatusCode}.");
        }
    }
}

/// <summary>The message is written by AuditMesh and can be shown. What a registry or a program said is not a part of it.</summary>
internal sealed class UpdateException(string message, Exception? inner = null) : Exception(message, inner);
