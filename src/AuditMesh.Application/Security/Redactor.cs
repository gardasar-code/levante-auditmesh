using System.Text.RegularExpressions;

namespace Levante.AuditMesh.Application.Security;

/// <summary>
/// Removes values that look like credentials from text that is stored or shown: excerpts, reports, provider errors. It is the last
/// line of defense and not a reason to collect more: an unusual credential passes.
/// </summary>
public static partial class Redactor
{
    public const string Mark = "[REDACTED]";

    // The engine without backtracking works in linear time: the text comes from an analyzed repository.
    private const RegexOptions Options = RegexOptions.NonBacktracking | RegexOptions.CultureInvariant;

    public static string Redact(string text)
    {
        // The number of lines stays the same: evidence is quoted by line numbers.
        text = PrivateKey().Replace(text, static match => Mark + new string('\n', match.ValueSpan.Count('\n')));
        text = UrlCredentials().Replace(text, $"$1{Mark}@");
        text = KnownToken().Replace(text, Mark);
        text = AuthorizationHeader().Replace(text, $"$1{Mark}");
        text = PasswordAssignment().Replace(text, $"$1{Mark}");
        return SecretAssignment().Replace(text, static match => LooksRandom(match.Groups[2].ValueSpan)
            ? $"{match.Groups[1].Value}{Mark}"
            : match.Value);
    }

    /// <summary>
    /// Keeps code readable: <c>token = GetToken()</c> or <c>cancellationToken = default</c> are not credentials. A literal in quotes
    /// or a value with digits is treated as one.
    /// </summary>
    private static bool LooksRandom(ReadOnlySpan<char> value) =>
        value[0] is '"' or '\'' || value.ContainsAnyInRange('0', '9');

    [GeneratedRegex(@"-----BEGIN [A-Z ]*PRIVATE KEY-----[\s\S]*?(-----END [A-Z ]*PRIVATE KEY-----|\z)", Options)]
    private static partial Regex PrivateKey();

    [GeneratedRegex(@"([a-zA-Z][a-zA-Z0-9+.-]*://)[^\s/@""'<>]+@", Options)]
    private static partial Regex UrlCredentials();

    /// <summary>GitHub, GitLab, Slack, AWS, Google, model providers and JSON web tokens.</summary>
    [GeneratedRegex(
        @"gh[pousr]_[A-Za-z0-9]{20,}|github_pat_[A-Za-z0-9_]{20,}|glpat-[A-Za-z0-9_-]{16,}|xox[abprs]-[A-Za-z0-9-]{10,}"
        + @"|A[KS]IA[A-Z0-9]{16}|AIza[A-Za-z0-9_-]{30,}|sk-[A-Za-z0-9_-]{16,}"
        + @"|eyJ[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]*",
        Options)]
    private static partial Regex KnownToken();

    [GeneratedRegex(@"((?i:authorization)\s*[:=]\s*[""']?(?i:bearer|basic)\s+)[^\s""',;]+", Options)]
    private static partial Regex AuthorizationHeader();

    private const string Value = @"(""[^""\r\n]{6,}""|'[^'\r\n]{6,}'|[^\s""',;(){}\[\]]{6,})";
    private const string Assign = @"[A-Za-z0-9_]*[""']?\s*[:=]\s*)";

    [GeneratedRegex(@"((?i:password|passwd|pwd)" + Assign + Value, Options)]
    private static partial Regex PasswordAssignment();

    [GeneratedRegex(@"((?i:secret|token|api[_-]?key|access[_-]?key|private[_-]?key|credential)" + Assign + Value, Options)]
    private static partial Regex SecretAssignment();
}
