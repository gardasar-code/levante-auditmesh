namespace Levante.AuditMesh.Application.Settings;

/// <summary>What an address of a receiver looks like. The same rule holds for one from a secret.</summary>
public static class NotificationAddress
{
    public const string Rule = "An https:// URL is needed, or http:// inside the own network. A URL with parameters or credentials belongs into urlRef.";

    public static bool IsValid(string text) =>
        Uri.TryCreate(text, UriKind.Absolute, out var url) && url.Scheme is "https" or "http" && url is { UserInfo: "", Query: "", Fragment: "" };
}
