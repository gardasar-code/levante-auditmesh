using System.Text;
using System.Text.RegularExpressions;

namespace Levante.AuditMesh.Application.Planning;

/// <summary>Patterns of excluded files: <c>**</c> crosses directories, <c>*</c> and <c>?</c> do not.</summary>
public sealed class GlobPattern
{
    private readonly Regex _regex;

    public GlobPattern(string pattern)
    {
        var text = new StringBuilder("^");
        for (var index = 0; index < pattern.Length; index++)
        {
            if (pattern.AsSpan(index).StartsWith("**/"))
            {
                text.Append("(?:.*/)?");
                index += 2;
            }
            else if (pattern.AsSpan(index).StartsWith("**"))
            {
                text.Append(".*");
                index++;
            }
            else
            {
                text.Append(pattern[index] switch
                {
                    '*' => "[^/]*",
                    '?' => "[^/]",
                    var symbol => Regex.Escape(symbol.ToString()),
                });
            }
        }

        // \z and not $: a file name can end with a line break.
        _regex = new Regex(text.Append(@"\z").ToString(), RegexOptions.NonBacktracking | RegexOptions.CultureInvariant | RegexOptions.Singleline);
    }

    public bool IsMatch(string path) => _regex.IsMatch(path);
}
