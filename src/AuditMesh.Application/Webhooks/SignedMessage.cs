using System.Security.Cryptography;
using System.Text;

namespace Levante.AuditMesh.Application.Webhooks;

/// <summary>Signatures of messages between servers. The raw bytes are signed, so a message is checked before anybody reads it.</summary>
public static class SignedMessage
{
    public const string IdHeader = "webhook-id";
    public const string TimeHeader = "webhook-timestamp";
    public const string SignatureHeader = "webhook-signature";
    private const string KeyPrefix = "whsec_";
    private const string Version = "v1,";

    /// <summary>A key in the format of Standard Webhooks: base64 with a prefix.</summary>
    public static bool IsStandardKey(string secret) => secret.StartsWith(KeyPrefix, StringComparison.Ordinal);

    /// <summary>Standard Webhooks: the id, the moment and the body are signed together.</summary>
    public static string Sign(string secret, string id, string timestamp, ReadOnlySpan<byte> body)
    {
        byte[] content = [.. Encoding.UTF8.GetBytes($"{id}.{timestamp}."), .. body];
        return Version + Convert.ToBase64String(HMACSHA256.HashData(Key(secret), content));
    }

    /// <param name="secret">The key.</param>
    /// <param name="id">Id of the message.</param>
    /// <param name="timestamp">Seconds since 1970.</param>
    /// <param name="signatures">One or more, separated by spaces: a server signs with two keys while one is replaced.</param>
    /// <param name="body">The body.</param>
    public static bool IsSigned(string secret, string id, string timestamp, string signatures, ReadOnlySpan<byte> body)
    {
        var expected = Encoding.UTF8.GetBytes(Sign(secret, id, timestamp, body));
        var found = false;
        foreach (var signature in signatures.Split(' '))
        {
            found |= CryptographicOperations.FixedTimeEquals(expected, Encoding.UTF8.GetBytes(signature));
        }

        return found;
    }

    /// <summary>GitHub: "sha256=" and the hexadecimal digits of the body alone.</summary>
    public static bool IsSignedByGitHub(string secret, string signature, ReadOnlySpan<byte> body) => CryptographicOperations.FixedTimeEquals(
        Encoding.ASCII.GetBytes("sha256=" + Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), body))), Encoding.UTF8.GetBytes(signature));

    /// <summary>Compares digests, so that the length of the secret is not shown either.</summary>
    public static bool IsSame(string secret, string value) =>
        CryptographicOperations.FixedTimeEquals(SHA256.HashData(Encoding.UTF8.GetBytes(secret)), SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    private static byte[] Key(string secret)
    {
        if (!IsStandardKey(secret))
        {
            return Encoding.UTF8.GetBytes(secret);
        }

        var text = secret[KeyPrefix.Length..];
        var key = new byte[text.Length];
        return Convert.TryFromBase64String(text, key, out var length) && length > 0
            ? key[..length]
            : throw new InvalidOperationException("The key of a webhook is damaged: base64 is expected after its prefix.");
    }
}
