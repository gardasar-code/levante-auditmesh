using System.Text.RegularExpressions;

namespace Levante.AuditMesh.Tests.Unit;

/// <summary>The portal translates reasons of the API by their text. A text that changes here has to change there.</summary>
public sealed partial class ReasonTests
{
    [Fact]
    public void Should_Find_Every_Translated_Reason_In_The_Source_When_The_Portal_Lists_It()
    {
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "Levante.AuditMesh.slnx")))
        {
            root = Path.GetDirectoryName(root)!;
        }

        var source = Path.Combine(root, "src");
        var texts = Directory.EnumerateFiles(source, "*.cs", SearchOption.AllDirectories)
            .Where(static path => !path.Contains("/obj/", StringComparison.Ordinal) && !path.Contains("/bin/", StringComparison.Ordinal))
            .SelectMany(static path => Literal().Matches(File.ReadAllText(path))).Select(static match => Normalize(match.Groups[1].Value)).ToHashSet(StringComparer.Ordinal);
        var translated = Entry().Matches(File.ReadAllText(Path.Combine(source, "AuditMesh.Portal/src/i18n/reasons.ts")))
            .Select(static match => match.Groups[1].Success ? match.Groups[1].Value : match.Groups[2].Value).ToList();

        Assert.True(translated.Count > 100);
        Assert.Equal([], [.. translated.Where(text => !texts.Contains(Normalize(text)))]);
    }

    /// <summary>Only the place of a value counts, not its name.</summary>
    private static string Normalize(string text) => Value().Replace(text, "{}");

    [GeneratedRegex("\"((?:[^\"\\\\\\r\\n]|\\\\.)*)\"")]
    private static partial Regex Literal();

    [GeneratedRegex("""^  \[(?:'([^']*)'|"([^"]*)"), '""", RegexOptions.Multiline)]
    private static partial Regex Entry();

    [GeneratedRegex(@"\{[^{}]*\}")]
    private static partial Regex Value();
}
