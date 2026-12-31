using System.Buffers;
using System.Diagnostics.CodeAnalysis;

namespace Levante.AuditMesh.Domain;

/// <summary>A full git object id of a commit, SHA-1 or SHA-256. Short ids are refused: they can become ambiguous.</summary>
public readonly record struct CommitSha : ITextValue<CommitSha>
{
    private static readonly SearchValues<char> LowercaseHex = SearchValues.Create("0123456789abcdef");

    private readonly string? _value;

    private CommitSha(string value) => _value = value;

    public string Value => _value ?? throw new InvalidOperationException("The commit id is not set.");

    public static CommitSha Parse(string value) =>
        TryParse(value, out var sha)
            ? sha
            : throw new FormatException("A commit id must be 40 or 64 lowercase hexadecimal characters.");

    public static bool TryParse([NotNullWhen(true)] string? value, out CommitSha sha)
    {
        if (value is { Length: 40 or 64 } && !value.AsSpan().ContainsAnyExcept(LowercaseHex))
        {
            sha = new CommitSha(value);
            return true;
        }

        sha = default;
        return false;
    }

    public override string ToString() => Value;
}
