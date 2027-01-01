using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Levante.AuditMesh.Application.Agents;
using Levante.AuditMesh.Application.Planning;
using Levante.AuditMesh.Application.Security;

namespace Levante.AuditMesh.Application.Repairs;

/// <param name="Path">Path in the repository.</param>
/// <param name="BeforeId">Git id of the content the edits belong to.</param>
/// <param name="AfterId">Git id of the result.</param>
/// <param name="Content">The result.</param>
/// <param name="Diff">For people. Values that look like credentials are removed from it.</param>
public sealed record ChangedFile(string Path, string BeforeId, string AfterId, ReadOnlyMemory<byte> Content, string Diff);

/// <summary>
/// Turns the edits of an agent into files, or refuses them (ADR-036). The limits do not depend on what the agent says: a few lines of
/// source files that it was shown, nothing that a build or a pipeline executes, and nothing a reviewer cannot see.
/// </summary>
public static class PatchBuilder
{
    public const int MaxFiles = 5;
    public const int MaxLines = 200;

    private const int MaxLineLength = 1000;
    private const int Context = 3;

    private static readonly UTF8Encoding Strict = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".cs", ".razor", ".cshtml", ".ts", ".tsx", ".mts", ".cts", ".js", ".jsx", ".mjs", ".cjs", ".vue", ".svelte", ".java", ".kt", ".go", ".rs", ".py", ".rb", ".php", ".sql",
    };

    /// <summary>Names a build or a test run looks for. A tool can be told to use any other file, so the list cannot be complete.</summary>
    private static readonly HashSet<string> Tools = new(StringComparer.OrdinalIgnoreCase)
    {
        "setup.py", "conftest.py", "noxfile.py", "fabfile.py", "tasks.py", "build.rs", "build.cs", "gruntfile.js", "gulpfile.js", "gulpfile.ts", "jakefile.js", "rakefile.rb",
    };

    /// <param name="edits">Edits of the agent.</param>
    /// <param name="files">Files it was shown, as they are in the commit.</param>
    /// <param name="tests">Directory of the tests, which a repair must not change. Null: there is none.</param>
    /// <exception cref="MalformedAnswerException">The edits are not acceptable.</exception>
    public static IReadOnlyList<ChangedFile> Build(IReadOnlyList<RepairEdit> edits, IReadOnlyDictionary<string, (string Id, byte[] Bytes)> files, string? tests)
    {
        var groups = edits.GroupBy(static edit => edit.Path, StringComparer.Ordinal).OrderBy(static group => group.Key, StringComparer.Ordinal).ToList();
        Require(groups.Count is > 0 and <= MaxFiles, $"A repair changes 1 to {MaxFiles} files.");
        Require(
            edits.All(static edit => edit.StartLine > 0 && edit.EndLine >= edit.StartLine)
            && edits.Sum(static edit => (long)edit.EndLine - edit.StartLine + 1 + edit.Lines.Count) <= MaxLines,
            $"A repair changes up to {MaxLines} lines, and an edit replaces lines that exist.");
        return
        [
            .. groups.Select(group =>
            {
                Require(files.ContainsKey(group.Key), "Only files of the evidence can be changed.");
                Require(IsAllowed(group.Key, tests), "Files of builds, pipelines, tools and tests are not changed, only source files.");
                var (id, bytes) = files[group.Key];
                return Change(group.Key, id, bytes, [.. group.OrderBy(static edit => edit.StartLine)]);
            }),
        ];
    }

    /// <summary>What a computer executes without asking is not up to an agent.</summary>
    public static bool IsAllowed(string path, string? tests)
    {
        var name = path[(path.LastIndexOf('/') + 1)..];
        return Extensions.Contains(Path.GetExtension(name))
            && !path.Split('/').Any(static part => part.StartsWith('.') || part is "node_modules")
            && !name.Contains(".config.", StringComparison.OrdinalIgnoreCase)
            && !name.Contains(".conf.", StringComparison.OrdinalIgnoreCase)
            && !Tools.Contains(name)
            && !FileClassifier.IsTest(path)
            && (tests is null || !path.StartsWith($"{tests}/", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The id git gives to a content, in the kind of hash the repository uses.</summary>
    [SuppressMessage("Security", "CA5350:Do Not Use Weak Cryptographic Algorithms", Justification = "Git names objects this way. The approval uses SHA-256.")]
    public static string ObjectId(ReadOnlySpan<byte> content, int length)
    {
        byte[] data = [.. Encoding.ASCII.GetBytes(string.Create(CultureInfo.InvariantCulture, $"blob {content.Length}\0")), .. content];
        return Convert.ToHexStringLower(length == 64 ? SHA256.HashData(data) : SHA1.HashData(data));
    }

    private static ChangedFile Change(string path, string id, byte[] bytes, IReadOnlyList<RepairEdit> edits)
    {
        Require(ObjectId(bytes, id.Length) == id, "The file is not the one of the commit.");
        var marked = bytes.AsSpan().StartsWith("\uFEFF"u8);
        var text = Decode(marked ? bytes.AsSpan(3) : bytes);
        var breaks = text.Count('\n');
        var windows = text.AsSpan().Count("\r\n");
        // A guess would change lines nobody asked for.
        Require((windows == 0 || windows == breaks) && text.Count('\r') == windows, "The file mixes kinds of line breaks.");
        var end = windows > 0 ? "\r\n" : "\n";
        var before = text.Split(end);
        var count = before is [.., ""] ? before.Length - 1 : before.Length;
        var shown = Redactor.Redact(string.Join('\n', before)).Split('\n');
        List<string> after = [];
        var next = 0;
        foreach (var edit in edits)
        {
            Require(edit.StartLine > next && edit.EndLine <= count, "The lines of an edit do not exist or belong to another edit too.");
            Require(before.AsSpan((edit.StartLine - 1)..edit.EndLine).SequenceEqual(shown.AsSpan((edit.StartLine - 1)..edit.EndLine)), "A line with a removed value cannot be changed.");
            Require(edit.Lines.All(IsVisible), "A new line is too long or has characters that a reader does not see.");
            var added = string.Join('\n', edit.Lines);
            Require(Redactor.Redact(added) == added, "A new line looks like a credential.");
            after.AddRange(before[next..(edit.StartLine - 1)]);
            after.AddRange(edit.Lines);
            next = edit.EndLine;
        }

        after.AddRange(before[next..]);
        var result = Encode((marked ? "\uFEFF" : string.Empty) + string.Join(end, after));
        Require(!result.AsSpan().SequenceEqual(bytes), "The repair changes nothing.");
        return new ChangedFile(path, id, ObjectId(result, id.Length), result, Diff(path, shown, count, edits));
    }

    private static string Diff(string path, string[] lines, int count, IReadOnlyList<RepairEdit> edits)
    {
        var text = new StringBuilder($"--- a/{path}\n+++ b/{path}\n");
        var shift = 0;
        for (var index = 0; index < edits.Count;)
        {
            var last = index;
            while (last + 1 < edits.Count && edits[last + 1].StartLine - edits[last].EndLine <= (2 * Context) + 1)
            {
                last++;
            }

            var hunk = edits.Skip(index).Take(last - index + 1).ToList();
            var (from, to) = (Math.Max(1, hunk[0].StartLine - Context), Math.Min(count, hunk[^1].EndLine + Context));
            var grown = hunk.Sum(static edit => edit.Lines.Count - (edit.EndLine - edit.StartLine + 1));
            var size = to - from + 1 + grown;
            text.Append(CultureInfo.InvariantCulture, $"@@ -{from},{to - from + 1} +{(size == 0 ? from + shift - 1 : from + shift)},{size} @@\n");
            var next = from;
            foreach (var edit in hunk)
            {
                Write(' ', lines[(next - 1)..(edit.StartLine - 1)]);
                Write('-', lines[(edit.StartLine - 1)..edit.EndLine]);
                Write('+', edit.Lines);
                next = edit.EndLine + 1;
            }

            Write(' ', lines[(next - 1)..to]);
            shift += grown;
            index = last + 1;
        }

        return text.ToString();

        void Write(char sign, IEnumerable<string> part)
        {
            foreach (var line in part)
            {
                text.Append(sign).Append(line).Append('\n');
            }
        }
    }

    /// <summary>Text that is shown in another order than it is executed, or not at all, fools a reviewer.</summary>
    private static bool IsVisible(string line) => line.Length <= MaxLineLength && line.EnumerateRunes().All(static symbol => symbol.Value is '\t' or ' '
        || (symbol != Rune.ReplacementChar && !IsBlank(symbol.Value) && Rune.GetUnicodeCategory(symbol) is not (UnicodeCategory.Control or UnicodeCategory.Format
            or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator or UnicodeCategory.SpaceSeparator or UnicodeCategory.PrivateUse or UnicodeCategory.OtherNotAssigned)));

    /// <summary>
    /// Letters, marks and signs that fonts draw as nothing: Default_Ignorable_Code_Point of Unicode where the category does not tell, and the
    /// empty Braille pattern. Some of them are allowed in names of variables.
    /// </summary>
    private static bool IsBlank(int symbol) => symbol is 0x034F or (>= 0x115F and <= 0x1160) or (>= 0x17B4 and <= 0x17B5) or (>= 0x180B and <= 0x180F) or 0x2800 or 0x3164
        or (>= 0xFE00 and <= 0xFE0F) or 0xFFA0 or (>= 0xE0000 and <= 0xE0FFF);

    private static string Decode(ReadOnlySpan<byte> bytes)
    {
        try
        {
            return Strict.GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            throw new MalformedAnswerException("The file is not text in UTF-8.");
        }
    }

    private static byte[] Encode(string text) => Strict.GetBytes(text);

    private static void Require(bool condition, string problem)
    {
        if (!condition)
        {
            throw new MalformedAnswerException(problem);
        }
    }
}
